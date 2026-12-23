import SwiftUI
import UIKit

/// The connect pages for `-demo <screen>`, fed without network and without the Keychain.
enum ConnectDemo: String, Sendable {
    case connect, connected, accounts, pair
    case searching = "connect-searching", found = "connect-found", nothing = "connect-nothing", denied = "connect-denied"
    case connecting = "connect-loading", noServer = "connect-error"
    case expired = "pair-expired", signedOut = "accounts-signed-out", signOut = "sign-out"

    static func requested(in arguments: [String]) -> ConnectDemo? {
        guard let index = arguments.firstIndex(of: "-demo"), arguments.indices.contains(index + 1) else { return nil }
        return ConnectDemo(rawValue: arguments[index + 1])
    }

    @MainActor func makeModel() -> ConnectModel {
        let server = ServerOrigin(scheme: "https", host: "jularr.example.com")
        let store = AccountStore(secrets: MemorySecrets(), defaults: nil)
        let names: [String] = switch self {
        case .accounts, .signedOut: ["Mira", "Jonas"]
        case .connected, .signOut: ["Mira"]
        default: []
        }
        for (index, name) in names.enumerated() {
            _ = try? store.add(server: server, remoteID: Int64(index + 1), name: name, token: "demo-\(name)")
        }
        if self == .signedOut, let jonas = store.accounts.last { store.markSignedOut(jonas.id, refused: "demo-Jonas") }

        let model = ConnectModel(store: store, gateway: DemoGateway(), search: DemoSearch(screen: self),
                                 defaults: nil, deviceName: UIDevice.current.model)
        model.server = server
        switch self {
        case .connecting:
            model.input = server.string
            model.address = .connecting
        case .noServer:
            model.input = server.string
            model.address = .failed(.noServer)
        case .pair, .expired:
            let pairing = Pairing(id: "demo", code: "482913", deadline: .now.addingTimeInterval(360))
            model.pairing = self == .pair ? .waiting(pairing) : .expired(pairing)
            model.path = [.pairing]
        case .signedOut:
            model.signedOutNotice = store.accounts.last
        case .signOut:
            model.askSignOut = store.accounts.first
        case .connect, .connected, .accounts, .searching, .found, .nothing, .denied:
            break
        }
        return model
    }
}

/// Answers like a server that cannot be reached, so a demo screen never changes under the camera.
struct DemoGateway: ServerGateway {
    func checkServer(_ origin: ServerOrigin) async throws { throw APIError.unreachable }
    func publicURL(_ origin: ServerOrigin) async throws -> String? { nil }
    func startPairing(_ origin: ServerOrigin, deviceName: String, replacing: String?) async throws -> Pairing { throw APIError.unreachable }
    func claim(_ origin: ServerOrigin, pairingID: String) async throws -> String? { nil }
    func profileName(_ origin: ServerOrigin, token: SessionToken) async throws -> String { throw APIError.unreachable }
    func accountID(_ origin: ServerOrigin, token: SessionToken) async throws -> Int64 { throw APIError.unreachable }
    func texts(_ origin: ServerOrigin, token: SessionToken) async throws -> [String: String] { throw APIError.unreachable }
    func signOut(_ origin: ServerOrigin, token: SessionToken) async throws {}
}

/// The home network of a demo screen; nothing is sent.
struct DemoSearch: ServerSearch {
    let screen: ConnectDemo

    func events() -> AsyncStream<SearchEvent> {
        AsyncStream { continuation in
            switch screen {
            // Stays open, so the page goes on searching under the camera.
            case .searching: return
            case .found:
                for (name, host) in [("Wohnzimmer", "192.0.2.10"), ("Jularr", "192.0.2.20")] {
                    let origin = ServerOrigin(scheme: "http", host: host, port: 8097)
                    continuation.yield(.found(FoundServer(origin: origin, name: name)))
                }
            case .denied: continuation.yield(.denied)
            default: break
            }
            continuation.finish()
        }
    }
}

struct ConnectDemoView: View {
    @State private var model: ConnectModel

    init(screen: ConnectDemo) {
        _model = State(initialValue: screen.makeModel())
    }

    var body: some View {
        ConnectRootView(model: model) { _ in
            AccountSession(model: (try? AppModel(demo: DemoSource())) ?? AppModel(source: DemoSource()), pictures: .shared)
        }
            .overlay(alignment: .topLeading) { ImageStatus() }
    }
}
