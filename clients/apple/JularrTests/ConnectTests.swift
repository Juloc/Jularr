import Foundation
import Synchronization
import Testing
@testable import Jularr

private let home = ServerOrigin(scheme: "https", host: "jularr.example.com")

/// A value that closures on other threads may change.
private final class Locked<Value: Sendable>: Sendable {
    private let stored: Mutex<Value>

    init(_ value: Value) { stored = Mutex(value) }

    var value: Value { stored.withLock { $0 } }
    func change(_ update: (Value) -> Value) { stored.withLock { $0 = update($0) } }
}

struct ServerAddressTests {
    @Test(arguments: [
        ("jularr.example.com", "https://jularr.example.com"),
        ("  HTTPS://Jularr.Example.com:443/  ", "https://jularr.example.com"),
        ("jularr.example.com:8443/Home?x=1", "https://jularr.example.com:8443"),
        ("https://192.0.2.10", "https://192.0.2.10"),
        ("192.0.2.10", "https://192.0.2.10")
    ])
    func normalises(input: String, expected: String) throws {
        #expect(try ServerAddress.candidates(input).map(\.string) == [expected])
    }

    @Test func localAddressWithoutSchemeMayFallBackToHttp() throws {
        #expect(try ServerAddress.candidates("192.168.1.20:8097").map(\.string) == ["https://192.168.1.20:8097", "http://192.168.1.20:8097"])
        #expect(try ServerAddress.candidates("fd00::1").map(\.string) == ["https://[fd00::1]", "http://[fd00::1]"])
    }

    @Test(arguments: ["http://localhost:8097", "http://server", "http://nas.local", "http://10.0.0.2", "http://172.31.0.1",
                      "http://192.168.0.1", "http://127.0.0.1", "http://[::1]:8097", "http://[fe80::1]"])
    func httpForLocalAddresses(input: String) throws {
        #expect(try ServerAddress.candidates(input).first?.scheme == "http")
    }

    @Test(arguments: ["http://jularr.example.com", "http://192.0.2.10", "http://172.32.0.1", "http://8.8.8.8", "http://3232235777",
                      "http://0x7f000001", "http://010.0.0.1", "http://local.example.com", "http://[2001:db8::1]"])
    func httpNotOutsideTheHomeNetwork(input: String) {
        #expect(throws: AddressError.insecureRemote) { try ServerAddress.candidates(input) }
    }

    @Test(arguments: ["ftp://server", "https://user:secret@jularr.example.com", "https://", "two words", "https://a..b"])
    func refusesWhatIsNoAddress(input: String) {
        #expect(throws: AddressError.invalid) { try ServerAddress.candidates(input) }
    }

    @Test func emptyIsItsOwnCase() {
        #expect(throws: AddressError.empty) { try ServerAddress.candidates("   ") }
    }
}

struct TokenOriginTests {
    private let client = APIClient(origin: home, token: SessionToken("test-token"))

    @Test(arguments: ["/api/v1/profiles", "https://jularr.example.com/api/v1/covers/1/poster", "https://JULARR.example.com:443/x"])
    func ownOriginGetsTheToken(reference: String) throws {
        #expect(try client.request(reference).value(forHTTPHeaderField: "Authorization") == "Bearer test-token")
    }

    @Test(arguments: ["https://other.example.com/x", "//other.example.com/x", "http://jularr.example.com/x",
                      "https://jularr.example.com:8443/x", "https://jularr.example.com.evil.example/x",
                      "https://jularr.example.com@other.example.com/x"])
    func noOtherOriginGetsTheToken(reference: String) throws {
        #expect(try client.request(reference).value(forHTTPHeaderField: "Authorization") == nil)
    }

    @Test func redirectIsNotFollowed() async throws {
        let from = try #require(URL(string: "https://jularr.example.com/a"))
        let to = try #require(URL(string: "https://other.example.com/b"))
        let response = try #require(HTTPURLResponse(url: from, statusCode: 302, httpVersion: nil, headerFields: ["Location": to.absoluteString]))
        let task = URLSession.shared.dataTask(with: from)
        let next = await NoRedirects().urlSession(.shared, task: task, willPerformHTTPRedirection: response, newRequest: URLRequest(url: to))
        #expect(next == nil)
    }
}

/// Answers requests without a network and remembers what was sent.
private final class Stub: URLProtocol, @unchecked Sendable {
    struct Answer: Sendable {
        var status = 200
        var headers: [String: String] = [:]
        var body = "{}"
    }

    static let answers = Mutex<[Answer]>([])
    static let sent = Mutex<[String?]>([])

    static func session(_ list: [Answer]) -> URLSession {
        answers.withLock { $0 = list }
        sent.withLock { $0 = [] }
        return APIClient.makeSession(protocols: [Stub.self])
    }

    override class func canInit(with request: URLRequest) -> Bool { true }
    override class func canonicalRequest(for request: URLRequest) -> URLRequest { request }
    override func stopLoading() {}

    override func startLoading() {
        let authorization = request.value(forHTTPHeaderField: "Authorization")
        Stub.sent.withLock { $0.append(authorization) }
        let answer = Stub.answers.withLock { $0.isEmpty ? Answer(status: 500) : $0.removeFirst() }
        guard let url = request.url,
              let response = HTTPURLResponse(url: url, statusCode: answer.status, httpVersion: "HTTP/1.1", headerFields: answer.headers) else { return }
        client?.urlProtocol(self, didReceive: response, cacheStoragePolicy: .notAllowed)
        client?.urlProtocol(self, didLoad: Data(answer.body.utf8))
        client?.urlProtocolDidFinishLoading(self)
    }
}

/// The stub's answers are shared, so these run one after another.
@Suite(.serialized)
struct APIClientTests {
    @Test(arguments: [
        (401, APIError.unauthorized), (403, .forbidden), (404, .notFound), (302, .invalidResponse),
        (500, .server(status: 500, code: "internal_error"))
    ])
    func mapsErrors(status: Int, error: APIError) async {
        let session = Stub.session([.init(status: status, body: #"{"status":500,"code":"internal_error"}"#)])
        await #expect(throws: error) { try await APIClient(origin: home, session: session).send("/x") }
    }

    @Test func busyCarriesTheWait() async {
        let session = Stub.session([.init(status: 503, headers: ["Retry-After": "7"])])
        await #expect(throws: APIError.busy(retryAfter: 7)) { try await APIClient(origin: home, session: session).send("/x") }
    }

    @Test func renewedTokenIsKept() async throws {
        let kept = Locked<[String]>([])
        let token = SessionToken("old") { _, renewed in kept.change { $0 + [renewed] } }
        let session = Stub.session([.init(headers: [APIClient.tokenHeader: "new"]), .init()])
        let client = APIClient(origin: home, token: token, session: session)
        _ = try await client.send("/a")
        _ = try await client.send("/b")
        #expect(Stub.sent.withLock { $0 } == ["Bearer old", "Bearer new"])
        #expect(kept.value == ["new"])
    }

    @Test(arguments: ["GET", "POST"])
    func refusedWithAReplacedTokenIsTriedOnce(method: String) async throws {
        let token = SessionToken("old")
        let session = Stub.session([.init(status: 401, headers: [APIClient.tokenHeader: "new"]), .init()])
        _ = try await APIClient(origin: home, token: token, session: session).send("/a", method: method)
        #expect(Stub.sent.withLock { $0 } == ["Bearer old", "Bearer new"])
    }

    @Test func refusedWithTheSameTokenIsNotRepeated() async {
        let session = Stub.session([.init(status: 401), .init()])
        let client = APIClient(origin: home, token: SessionToken("old"), session: session)
        await #expect(throws: APIError.unauthorized) { try await client.send("/a", method: "POST") }
        #expect(Stub.sent.withLock { $0.count } == 1)
    }

    @Test func serverCheckKnowsJularr() async throws {
        let session = Stub.session([.init(body: #"[{"id":1,"locale":"en","name":"English","isRightToLeft":false}]"#)])
        try await LiveGateway(session: session).checkServer(home)
    }

    @Test(arguments: [(200, "<html></html>"), (200, "[]"), (404, "{}"), (302, "")])
    func serverCheckRefusesOthers(status: Int, body: String) async {
        let session = Stub.session([.init(status: status, body: body)])
        await #expect(throws: APIError.invalidResponse) { try await LiveGateway(session: session).checkServer(home) }
    }

    @Test func accountIdComesFromTheSignInState() async throws {
        let session = Stub.session([.init(body: #"{"isAuthenticated":true,"accountId":7,"profileId":9}"#), .init(body: #"{"accountId":null}"#)])
        let gateway = LiveGateway(session: session)
        #expect(try await gateway.accountID(home, token: SessionToken("test-token")) == 7)
        await #expect(throws: APIError.invalidResponse) { try await gateway.accountID(home, token: SessionToken("test-token")) }
    }

    @Test func claimTakesTheTokenFromTheHeader() async throws {
        let id = "0b7e7f1c-3f0a-4a43-9d55-0d9f1f6f2a11"
        let session = Stub.session([
            .init(body: #"{"isPaired":false}"#),
            .init(headers: [APIClient.tokenHeader: "test-token"], body: #"{"isPaired":true}"#)
        ])
        let gateway = LiveGateway(session: session)
        #expect(try await gateway.claim(home, pairingID: id) == nil)
        #expect(try await gateway.claim(home, pairingID: id) == "test-token")
    }
}

struct DateTests {
    @Test(arguments: ["2026-12-22T10:00:00Z", "2026-12-22T10:00:00+00:00", "2026-12-22T11:00:00+01:00", "2026-12-22T10:00:00"])
    func readsServerDates(text: String) {
        #expect(APIDate.parse(text)?.timeIntervalSince1970 == 1_797_933_600)
    }

    @Test func keepsSevenDigitsOfASecond() throws {
        let date = try #require(APIDate.parse("2026-12-22T10:00:00.1234567Z"))
        #expect(abs(date.timeIntervalSince1970 - 1_797_933_600.1234567) < 0.000_01)
    }

    @Test func refusesOtherText() {
        #expect(APIDate.parse("tomorrow") == nil)
    }
}

/// Claims answer from a list; the last entry repeats.
private final class ScriptedGateway: ServerGateway {
    let claims: Mutex<[Result<String?, APIError>]>

    init(_ claims: [Result<String?, APIError>]) { self.claims = Mutex(claims) }

    func claim(_ origin: ServerOrigin, pairingID: String) async throws -> String? {
        let next = claims.withLock { $0.count > 1 ? $0.removeFirst() : $0[0] }
        return try next.get()
    }

    func checkServer(_ origin: ServerOrigin) async throws {}
    func publicURL(_ origin: ServerOrigin) async throws -> String? { nil }
    func startPairing(_ origin: ServerOrigin, deviceName: String, replacing: String?) async throws -> Pairing { throw APIError.unreachable }
    func profileName(_ origin: ServerOrigin, token: SessionToken) async throws -> String { "Mira" }
    func accountID(_ origin: ServerOrigin, token: SessionToken) async throws -> Int64 { 1 }
    func texts(_ origin: ServerOrigin, token: SessionToken) async throws -> [String: String] { [:] }
    func signOut(_ origin: ServerOrigin, token: SessionToken) async throws {}
}

struct PairingTests {
    /// Runs on its own clock: every pause moves it on.
    private func outcome(_ claims: [Result<String?, APIError>], lasting: TimeInterval = 600) async throws -> PairingOutcome {
        let start = Date(timeIntervalSince1970: 1_000)
        let clock = Locked(start)
        var poller = PairingPoller(gateway: ScriptedGateway(claims))
        poller.now = { clock.value }
        poller.pause = { duration in
            let seconds = TimeInterval(duration.components.seconds)
            clock.change { $0.addingTimeInterval(seconds) }
        }
        return try await poller.wait(for: Pairing(id: "p", code: "123456", deadline: start.addingTimeInterval(lasting)), on: home)
    }

    @Test func waitsUntilClaimed() async throws {
        #expect(try await outcome([.success(nil), .success(nil), .success("test-token")]) == .claimed(token: "test-token"))
    }

    @Test func expiresWithTheCode() async throws {
        #expect(try await outcome([.success(nil)], lasting: 60) == .expired)
    }

    @Test func goneNearTheEndIsExpired() async throws {
        #expect(try await outcome([.failure(.notFound)], lasting: 20) == .expired)
    }

    @Test func goneEarlyIsRefused() async throws {
        #expect(try await outcome([.success(nil), .failure(.notFound)]) == .refused)
    }

    @Test func keepsAskingThroughTroubles() async throws {
        let claims: [Result<String?, APIError>] = [.failure(.busy(retryAfter: 2)), .failure(.unreachable), .success("test-token")]
        #expect(try await outcome(claims) == .claimed(token: "test-token"))
    }

    @Test func otherFailuresEndIt() async throws {
        #expect(try await outcome([.failure(.invalidResponse)]) == .failed(.invalidResponse))
    }

    @Test func wrongServerClockStillGivesTenMinutes() {
        let now = Date(timeIntervalSince1970: 10_000)
        #expect(Pairing.deadline(server: now.addingTimeInterval(590), now: now) == now.addingTimeInterval(590))
        #expect(Pairing.deadline(server: now.addingTimeInterval(-5), now: now) == now.addingTimeInterval(600))
        #expect(Pairing.deadline(server: now.addingTimeInterval(7200), now: now) == now.addingTimeInterval(600))
    }
}

@MainActor
struct AccountStoreTests {
    private let secrets = MemorySecrets()

    private func store(_ defaults: UserDefaults? = nil) -> AccountStore { AccountStore(secrets: secrets, defaults: defaults) }

    @Test func addsAndSwitches() throws {
        let store = store()
        let mira = try store.add(server: home, remoteID: 1, name: "Mira", token: "a")
        let jonas = try store.add(server: home, remoteID: 2, name: "Jonas", token: "b")
        #expect(store.active == jonas)
        store.activate(mira.id)
        #expect(store.active == mira)
        #expect(store.token(for: mira.id)?.value == "a")
        #expect(store.token(for: jonas.id)?.value == "b")
    }

    @Test func signingInAgainReplacesTheToken() throws {
        let store = store()
        let first = try store.add(server: home, remoteID: 1, name: "Mira", token: "a")
        let again = try store.add(server: home, remoteID: 1, name: "Mira", token: "c")
        #expect(store.accounts.count == 1)
        #expect(again.id == first.id)
        #expect(store.token(for: first.id)?.value == "c")
    }

    @Test func sameNameWithTwoIdsIsTwoAccounts() throws {
        let store = store()
        let first = try store.add(server: home, remoteID: 1, name: "Mira", token: "a")
        let second = try store.add(server: home, remoteID: 2, name: "Mira", token: "b")
        #expect(store.accounts.count == 2)
        #expect(store.token(for: first.id)?.value == "a")
        #expect(store.token(for: second.id)?.value == "b")
    }

    @Test func withoutAnIdNothingIsReplaced() throws {
        let store = store()
        let first = try store.add(server: home, remoteID: nil, name: nil, token: "a")
        let second = try store.add(server: home, remoteID: nil, name: nil, token: "b")
        #expect(store.accounts.map(\.name) == [home.host, home.host])
        #expect(store.token(for: first.id)?.value == "a")
        #expect(store.token(for: second.id)?.value == "b")
    }

    @Test func anIdReadLaterKeepsTheNewerEntry() throws {
        let store = store()
        let older = try store.add(server: home, remoteID: 1, name: "Mira", token: "a")
        let newer = try store.add(server: home, remoteID: nil, name: nil, token: "b")
        #expect(store.identify(newer.id, remoteID: 1) == newer.id)
        #expect(store.accounts.map(\.id) == [newer.id])
        #expect(try secrets.read(older.id.uuidString) == nil)
    }

    @Test func colorsFollowTheAccountAndNeighboursDiffer() throws {
        let store = store()
        for (remoteID, name) in [(Int64(1), "Mira"), (7, "Jonas"), (2, "Ada")] {
            try store.add(server: home, remoteID: remoteID, name: name, token: name)
        }
        // 7 gives the same number as 1, so the second one moves on, and the third one after it.
        #expect(store.accounts.colorIndices(of: 6) == [1, 2, 3])
        try store.add(server: home, remoteID: nil, name: "Ben", token: "b")
        let indices = store.accounts.colorIndices(of: 6)
        #expect(zip(indices, indices.dropFirst()).allSatisfy { $0 != $1 })
    }

    @Test func removeTakesTheTokenAway() throws {
        let store = store()
        let mira = try store.add(server: home, remoteID: 1, name: "Mira", token: "a")
        store.remove(mira.id)
        #expect(store.accounts.isEmpty)
        #expect(try secrets.read(mira.id.uuidString) == nil)
    }

    @Test func refusedTokenSignsOutButNotANewerOne() throws {
        let store = store()
        let mira = try store.add(server: home, remoteID: 1, name: "Mira", token: "a")
        store.markSignedOut(mira.id, refused: "older")
        #expect(store.accounts.first?.isSignedOut == false)
        store.markSignedOut(mira.id, refused: "a")
        #expect(store.accounts.first?.isSignedOut == true)
        #expect(store.token(for: mira.id) == nil)
    }

    @Test func renewalIsStoredAndNeverBringsARemovedAccountBack() throws {
        let store = store()
        let mira = try store.add(server: home, remoteID: 1, name: "Mira", token: "a")
        let token = try #require(store.token(for: mira.id))
        token.renew("b")
        #expect(try secrets.read(mira.id.uuidString) == "b")
        store.remove(mira.id)
        token.renew("c")
        #expect(try secrets.read(mira.id.uuidString) == nil)
    }

    @Test func renewalIsSeenThroughEveryLookUp() throws {
        let store = store()
        let mira = try store.add(server: home, remoteID: 1, name: "Mira", token: "a")
        let first = try #require(store.token(for: mira.id))
        let second = try #require(store.token(for: mira.id))
        first.renew("b")
        #expect(second.value == "b")
    }

    @Test func aReplacedTokenCannotOverwriteANewSignIn() throws {
        let store = store()
        let mira = try store.add(server: home, remoteID: 1, name: "Mira", token: "a")
        let old = try #require(store.token(for: mira.id))
        try store.add(server: home, remoteID: 1, name: "Mira", token: "c")
        old.renew("b")
        #expect(try secrets.read(mira.id.uuidString) == "c")
        #expect(store.token(for: mira.id)?.value == "c")
    }

    @Test func survivesARestartWithoutTokensInTheSettings() throws {
        let suite = "account-store-test"
        let defaults = try #require(UserDefaults(suiteName: suite))
        defaults.removePersistentDomain(forName: suite)
        defer { defaults.removePersistentDomain(forName: suite) }

        try store(defaults).add(server: home, remoteID: 1, name: "Mira", token: "test-token")
        let saved = try #require(defaults.data(forKey: "accounts"))
        #expect(!String(decoding: saved, as: UTF8.self).contains("test-token"))
        #expect(store(defaults).accounts.map(\.name) == ["Mira"])

        // Another device after a restore: the names are there, the tokens are not.
        #expect(AccountStore(secrets: MemorySecrets(), defaults: defaults).accounts.first?.isSignedOut == true)
    }
}

/// Fails the server check in one way and remembers where it was asked.
private final class FailingCheck: ServerGateway {
    let error: APIError
    let asked = Locked<[String]>([])

    init(_ error: APIError) { self.error = error }

    func checkServer(_ origin: ServerOrigin) async throws {
        asked.change { $0 + [origin.string] }
        throw error
    }

    func publicURL(_ origin: ServerOrigin) async throws -> String? { nil }
    func startPairing(_ origin: ServerOrigin, deviceName: String, replacing: String?) async throws -> Pairing { throw APIError.unreachable }
    func claim(_ origin: ServerOrigin, pairingID: String) async throws -> String? { nil }
    func profileName(_ origin: ServerOrigin, token: SessionToken) async throws -> String { "Mira" }
    func accountID(_ origin: ServerOrigin, token: SessionToken) async throws -> Int64 { 1 }
    func texts(_ origin: ServerOrigin, token: SessionToken) async throws -> [String: String] { [:] }
    func signOut(_ origin: ServerOrigin, token: SessionToken) async throws {}
}

@MainActor
struct HttpFallbackTests {
    private func asked(after error: APIError) async -> (origins: [String], address: ConnectModel.Address) {
        let gateway = FailingCheck(error)
        let store = AccountStore(secrets: MemorySecrets(), defaults: nil)
        let model = ConnectModel(store: store, gateway: gateway, search: DemoSearch(screen: .nothing), defaults: nil,
                                 deviceName: "iPhone")
        model.input = "192.168.1.20:8097"
        model.connect()
        await model.connectTask?.value
        return (gateway.asked.value, model.address)
    }

    @Test func badCertificateNeverLeadsToHttp() async {
        let result = await asked(after: .insecure)
        #expect(result.origins == ["https://192.168.1.20:8097"])
        #expect(result.address == .failed(.insecure))
    }

    @Test(arguments: [APIError.unreachable, .noTLS])
    func httpFollowsWhenHttpsCannotBeSpoken(error: APIError) async {
        let result = await asked(after: error)
        #expect(result.origins == ["https://192.168.1.20:8097", "http://192.168.1.20:8097"])
    }

    @Test(arguments: [URLError.Code.serverCertificateUntrusted, .serverCertificateHasUnknownRoot, .serverCertificateHasBadDate,
                      .serverCertificateNotYetValid, .clientCertificateRejected, .clientCertificateRequired])
    func certificateErrorsAreInsecure(code: URLError.Code) {
        #expect(APIError(URLError(code)) == .insecure)
        #expect(APIError(URLError(.secureConnectionFailed)) == .noTLS)
    }
}

struct ConnectTextsTests {
    @Test func serverWordsReplaceOurs() {
        var texts = ConnectTexts(language: "de")
        #expect(texts.who == "Wer schaut?")
        texts.server = ["tv.account_who": "Who is watching?"]
        #expect(texts.who == "Who is watching?")
        #expect(ConnectTexts(language: "en").next == "Continue")
        #expect(ConnectTexts(language: "id").next == "Lanjutkan")
        #expect(ConnectTexts(language: "fr").next == "Continue")
    }
}
