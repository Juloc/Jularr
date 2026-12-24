import Synchronization
import Testing
@testable import Jularr

private let living = FoundServer(origin: ServerOrigin(scheme: "http", host: "192.168.1.5", port: 8097), name: "Jularr")

/// Hands out one prepared stream for each search.
private final class PreparedSearch: ServerSearch {
    private let streams: Mutex<[AsyncStream<SearchEvent>]>

    init(_ streams: [AsyncStream<SearchEvent>]) { self.streams = Mutex(streams) }

    func events() -> AsyncStream<SearchEvent> {
        streams.withLock { $0.isEmpty ? AsyncStream { $0.finish() } : $0.removeFirst() }
    }
}

@MainActor
struct NearbyTests {
    private func model(_ streams: [AsyncStream<SearchEvent>]) -> ConnectModel {
        ConnectModel(store: AccountStore(secrets: MemorySecrets(), defaults: nil), gateway: DemoGateway(),
                     search: PreparedSearch(streams), defaults: nil, deviceName: "iPhone")
    }

    private func ended(_ events: [SearchEvent]) -> AsyncStream<SearchEvent> {
        AsyncStream { continuation in
            for event in events { continuation.yield(event) }
            continuation.finish()
        }
    }

    /// Lets the model take what was sent to it.
    private func wait(for nearby: ConnectModel.Nearby, in model: ConnectModel) async throws {
        for _ in 0..<1000 where model.nearby != nearby { try await Task.sleep(for: .milliseconds(5)) }
        #expect(model.nearby == nearby)
    }

    @Test func aRefusalShowsAtOnceAndEndsWithThePermission() async throws {
        let (stream, search) = AsyncStream.makeStream(of: SearchEvent.self)
        let model = model([stream])
        model.addressPageAppeared()
        search.yield(.denied)
        try await wait(for: .denied, in: model)
        search.yield(.allowed)
        try await wait(for: .searching, in: model)
        search.yield(.found(living))
        search.finish()
        await model.searchTask?.value
        #expect(model.nearby == .found([living]))
    }

    @Test func nothingFoundAfterThePermission() async {
        let model = model([ended([.denied, .allowed])])
        model.addressPageAppeared()
        await model.searchTask?.value
        #expect(model.nearby == .nothing)
    }

    @Test func aRefusalWhileNotActiveShowsOnlyAfterTheReturn() async {
        let model = model([ended([.denied]), ended([.denied])])
        model.sceneChanged(active: false)
        model.addressPageAppeared()
        await model.searchTask?.value
        #expect(model.nearby == .searching)
        model.sceneChanged(active: true)
        await model.searchTask?.value
        #expect(model.nearby == .denied)
    }

    @Test func comingBackFromTheSettingsSearchesAgain() async {
        let model = model([ended([.denied]), ended([.found(living)])])
        model.addressPageAppeared()
        await model.searchTask?.value
        #expect(model.nearby == .denied)
        model.sceneChanged(active: false)
        model.sceneChanged(active: true)
        await model.searchTask?.value
        #expect(model.nearby == .found([living]))
    }
}

private let outside = ServerOrigin(scheme: "https", host: "jularr.example.com")

/// A server at home that names `outside`, and the server there. Records what was asked.
private final class TwoWays: ServerGateway {
    struct State {
        var isHeld = false
        var names = true
        var outsideAnswers = true
        var asked: [ServerOrigin] = []
        var checked: [ServerOrigin] = []
        var wasCancelled = false
    }

    let state = Mutex(State())

    func publicURL(_ origin: ServerOrigin) async throws -> String? {
        state.withLock { $0.asked.append(origin) }
        do {
            while state.withLock({ $0.isHeld }) { try await Task.sleep(for: .milliseconds(5)) }
        } catch {
            state.withLock { $0.wasCancelled = true }
            throw error
        }
        return state.withLock { $0.names } ? outside.string : nil
    }

    func checkServer(_ origin: ServerOrigin) async throws {
        let answers = state.withLock {
            $0.checked.append(origin)
            return origin != outside || $0.outsideAnswers
        }
        if !answers { throw APIError.unreachable }
    }

    func startPairing(_ origin: ServerOrigin, deviceName: String, replacing: String?) async throws -> Pairing { throw APIError.unreachable }
    func claim(_ origin: ServerOrigin, pairingID: String) async throws -> String? { nil }
    func profileName(_ origin: ServerOrigin, token: SessionToken) async throws -> String { "Mira" }
    func accountID(_ origin: ServerOrigin, token: SessionToken) async throws -> Int64 { 1 }
    func texts(_ origin: ServerOrigin, token: SessionToken) async throws -> [String: String] { [:] }
    func signOut(_ origin: ServerOrigin, token: SessionToken) async throws {}
}

@MainActor
struct FoundPublicAddressTests {
    private let gateway = TwoWays()

    private var confirmed: FoundServer {
        var server = living
        server.publicAddress = outside
        return server
    }

    private func model(_ stream: AsyncStream<SearchEvent>) -> ConnectModel {
        ConnectModel(store: AccountStore(secrets: MemorySecrets(), defaults: nil), gateway: gateway,
                     search: PreparedSearch([stream]), defaults: nil, deviceName: "iPhone")
    }

    /// A search that found the server at home and is over, the lookup included.
    private func searched() async -> ConnectModel {
        let model = model(AsyncStream { continuation in
            continuation.yield(.found(living))
            continuation.finish()
        })
        model.addressPageAppeared()
        await model.searchTask?.value
        return model
    }

    private func wait(until condition: () -> Bool) async throws {
        for _ in 0..<1000 where !condition() { try await Task.sleep(for: .milliseconds(5)) }
        #expect(condition())
    }

    @Test func theHomeAddressShowsAtOnceAndThenThePublicOne() async throws {
        gateway.state.withLock { $0.isHeld = true }
        let (stream, search) = AsyncStream.makeStream(of: SearchEvent.self)
        let model = model(stream)
        model.addressPageAppeared()
        search.yield(.found(living))
        try await wait { model.nearby == .found([living]) }
        gateway.state.withLock { $0.isHeld = false }
        try await wait { model.nearby == .found([confirmed]) }
        // Answering again does not take the confirmed address away.
        search.yield(.found(living))
        search.finish()
        await model.searchTask?.value
        #expect(model.nearby == .found([confirmed]))
    }

    @Test func anUnconfirmedServerStaysAtHome() async {
        gateway.state.withLock { $0.names = false }
        let model = await searched()
        #expect(model.nearby == .found([living]))
    }

    @Test func aConfirmedAddressPairsWithoutAskingAgain() async {
        let model = await searched()
        let asked = gateway.state.withLock { $0.asked.count }
        model.connect(to: confirmed)
        await model.connectTask?.value
        #expect(model.server == outside)
        #expect(gateway.state.withLock { $0.checked } == [outside])
        #expect(gateway.state.withLock { $0.asked.count } == asked)
    }

    @Test func aConfirmedAddressThatDoesNotAnswerFallsBackHome() async {
        let model = await searched()
        let asked = gateway.state.withLock {
            $0.outsideAnswers = false
            return $0.asked.count
        }
        model.connect(to: confirmed)
        await model.connectTask?.value
        #expect(model.server == living.origin)
        #expect(gateway.state.withLock { $0.checked } == [outside, living.origin])
        #expect(gateway.state.withLock { $0.asked.count } == asked)
    }

    @Test func leavingThePageCancelsTheLookup() async throws {
        gateway.state.withLock { $0.isHeld = true }
        let model = model(AsyncStream { continuation in
            continuation.yield(.found(living))
            continuation.finish()
        })
        model.addressPageAppeared()
        try await wait { !gateway.state.withLock { $0.asked.isEmpty } }
        model.addressPageLeft()
        await model.searchTask?.value
        #expect(gateway.state.withLock { $0.wasCancelled })
        #expect(model.nearby == .found([living]))
    }
}
