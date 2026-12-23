import Synchronization
import Testing
@testable import Jularr

private let living = FoundServer(origin: ServerOrigin(scheme: "http", host: "192.168.1.5", port: 8097), name: "Wohnzimmer")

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
