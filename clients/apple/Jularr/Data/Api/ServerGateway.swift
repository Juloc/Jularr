import Foundation

struct Pairing: Equatable, Sendable {
    let id: String
    let code: String
    /// When the code stops working, by this device's clock.
    let deadline: Date

    /// A code lasts ten minutes; a device clock that disagrees with the server's must not end it at once or never.
    static func deadline(server: Date, now: Date) -> Date {
        server > now && server <= now.addingTimeInterval(660) ? server : now.addingTimeInterval(600)
    }
}

/// What the app asks of a server before and around signing in. The demo screens answer it without a network.
protocol ServerGateway: Sendable {
    func checkServer(_ origin: ServerOrigin) async throws
    /// The address the server is reached at from outside, as its administrator set it.
    func publicURL(_ origin: ServerOrigin) async throws -> String?
    func startPairing(_ origin: ServerOrigin, deviceName: String, replacing: String?) async throws -> Pairing
    /// The device token, once somebody confirmed the code; nil until then.
    func claim(_ origin: ServerOrigin, pairingID: String) async throws -> String?
    func profileName(_ origin: ServerOrigin, token: SessionToken) async throws -> String
    func accountID(_ origin: ServerOrigin, token: SessionToken) async throws -> Int64
    func texts(_ origin: ServerOrigin, token: SessionToken) async throws -> [String: String]
    func signOut(_ origin: ServerOrigin, token: SessionToken) async throws
}

struct LiveGateway: ServerGateway {
    var session: URLSession = APIClient.makeSession()

    private struct Locale: Decodable { let id: Int; let locale: String; let name: String }
    private struct Started: Decodable { let pairingId: String; let code: String; let expiresAt: Date }
    private struct Presentation: Decodable { let publicUrl: String? }
    private struct Start: Encodable { let deviceName: String; let devicePlatform: String; let replacesPairingId: String? }
    private struct Claim: Decodable { let isPaired: Bool }
    private struct Page<Item: Decodable>: Decodable { let items: [Item] }
    private struct Profile: Decodable { let displayName: String }
    private struct Authentication: Decodable { let accountId: Int64? }
    private struct Texts: Decodable { let texts: [String: String] }

    private func client(_ origin: ServerOrigin, _ token: SessionToken? = nil) -> APIClient {
        APIClient(origin: origin, token: token, session: session)
    }

    /// The list of UI languages needs no sign-in and every Jularr server has it.
    func checkServer(_ origin: ServerOrigin) async throws {
        do {
            let locales = try await client(origin).get([Locale].self, "/api/v1/localization/locales")
            if locales.isEmpty { throw APIError.invalidResponse }
        } catch let error as APIError {
            // Unreachable, insecure and busy say something of their own; every other answer is not Jularr's.
            switch error {
            case .unreachable, .insecure, .noTLS, .busy: throw error
            default: throw APIError.invalidResponse
            }
        }
    }

    /// Needs no sign-in, so no token is sent.
    func publicURL(_ origin: ServerOrigin) async throws -> String? {
        let client = client(origin)
        let data = try await client.send("/api/v1/instance/presentation", timeout: 4).data
        return try client.decode(Presentation.self, from: data).publicUrl
    }

    func startPairing(_ origin: ServerOrigin, deviceName: String, replacing: String?) async throws -> Pairing {
        let client = client(origin)
        let body = try JSONEncoder().encode(Start(deviceName: deviceName, devicePlatform: "iOS", replacesPairingId: replacing))
        let data = try await client.send("/api/v1/devices/pairings", method: "POST", body: body).data
        let started = try client.decode(Started.self, from: data)
        return Pairing(id: started.pairingId, code: started.code, deadline: Pairing.deadline(server: started.expiresAt, now: .now))
    }

    func claim(_ origin: ServerOrigin, pairingID: String) async throws -> String? {
        guard let id = UUID(uuidString: pairingID) else { throw APIError.invalidResponse }
        let client = client(origin)
        let answer = try await client.send("/api/v1/devices/pairings/\(id.uuidString.lowercased())/claim", method: "POST")
        guard try client.decode(Claim.self, from: answer.data).isPaired else { return nil }
        guard let token = answer.response.value(forHTTPHeaderField: APIClient.tokenHeader), !token.isEmpty else {
            throw APIError.invalidResponse
        }
        return token
    }

    func profileName(_ origin: ServerOrigin, token: SessionToken) async throws -> String {
        let page = try await client(origin, token).get(Page<Profile>.self, "/api/v1/profiles?page=1&pageSize=1")
        guard let name = page.items.first?.displayName else { throw APIError.invalidResponse }
        return name
    }

    /// The account behind the token: the server's one stable identity of it (a profile may be shared by old accounts).
    func accountID(_ origin: ServerOrigin, token: SessionToken) async throws -> Int64 {
        guard let id = try await client(origin, token).get(Authentication.self, "/api/v1/auth").accountId else {
            throw APIError.invalidResponse
        }
        return id
    }

    /// The server's own words, in the language of the profile: the TV app's keys, those of the favorites and the phone
    /// player that say the same here, and this app's own.
    func texts(_ origin: ServerOrigin, token: SessionToken) async throws -> [String: String] {
        let client = client(origin, token)
        var texts: [String: String] = [:]
        for prefix in ["tv.", "media.", "mobile.player_", "apple."] {
            let part = try await client.get(Texts.self, "/api/v1/localization/texts/current?prefix=\(prefix)").texts
            texts.merge(part) { _, new in new }
        }
        return texts
    }

    func signOut(_ origin: ServerOrigin, token: SessionToken) async throws {
        _ = try await client(origin, token).send("/api/v1/auth/session", method: "DELETE")
    }
}
