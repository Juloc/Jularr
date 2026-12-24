import Foundation
import Synchronization
import Testing
@testable import Jularr

/// Answers "a" only when told to; everything else at once.
private actor Gate {
    private var waiting: CheckedContinuation<Void, Never>?
    private var isOpen = false
    private(set) var isAsked = false

    func wait() async {
        isAsked = true
        if !isOpen { await withCheckedContinuation { waiting = $0 } }
    }

    func open() {
        isOpen = true
        waiting?.resume()
        waiting = nil
    }
}

private struct SlowSource: TitleSource {
    let gate = Gate()
    var failure: APIError?
    /// How long the suggestions take.
    var thinking = Duration.zero
    /// The library's hits, before the catalogs outside answer.
    var early: SearchResults?
    var playback: any PlaybackSource { DemoPlayback() }
    var settings: any SettingsSource { DemoSettings() }
    func personWorks(_ id: String, page: Int) async throws -> TitlePage { TitlePage(titles: [], hasMore: false) }

    func search(_ text: String, kind: TitleKind?) -> AsyncThrowingStream<SearchResults, any Error> {
        AsyncThrowingStream { output in
            Task {
                if let early { output.yield(early) }
                if text == "a" { await gate.wait() }
                if let failure { return output.finish(throwing: failure) }
                output.yield(SearchResults(here: [film(text)]))
                output.finish()
            }
        }
    }

    func suggestions(_ text: String, kind: TitleKind?) async throws -> [Title] {
        if thinking > .zero { try await Task.sleep(for: thinking) }
        return []
    }
    func remembered() async -> StartData? { nil }
    func remember(_ data: StartData) async {}
    func start() -> AsyncStream<StartPart> { AsyncStream { $0.finish() } }
    func details(_ id: String) -> AsyncStream<DetailsPart> { AsyncStream { $0.finish() } }
    func library(_ filter: LibraryFilter, page: Int) async throws -> TitlePage { TitlePage(titles: [], hasMore: false) }
    func libraryOptions(_ kind: TitleKind?) async throws -> FilterOptions { FilterOptions() }
    func watchlist(page: Int) async throws -> TitlePage { TitlePage(titles: [], hasMore: false) }
    func isWatchlisted(_ id: String) async throws -> Bool { false }
    func setWatchlisted(_ id: String, _ watchlisted: Bool) async throws {}
    func removeFromContinue(_ id: String) async throws {}
    func request(_ id: String) async throws {}
    func changeLanguage(request: Int64, to language: String) async throws {}
    func keepSearching(request: Int64) async throws {}
    func withdraw(request: Int64) async throws {}
    func requestState(_ id: String) async throws -> RequestState? { nil }
}

struct SearchOrderTests {
    @Test func libraryFirstThenTheCatalogsInTurnWithoutDoubles() {
        let results = SearchOrder.join(library: [film("own")],
                                       outside: [[film("a", .missing), film("own", .missing)],
                                                 [film("b"), film("c", .searching), film("a", .missing)]])
        #expect(results.here.map(\.id) == ["own", "b"])
        #expect(results.missing.map(\.id) == ["a", "c"])
    }
}

@MainActor
struct SearchModelTests {
    @Test func aLateAnswerDoesNotOverwriteANewerOne() async {
        let source = SlowSource()
        let search = SearchModel(source: source, debounce: .zero)
        search.search(for: "a")
        while await !source.gate.isAsked { await Task.yield() }
        search.search(for: "ab")
        await search.settle()
        await source.gate.open()
        for _ in 0..<100 { await Task.yield() }
        #expect(search.results.here.map(\.id) == ["ab"])
        #expect(search.phase == .results)
    }

    @Test func oneLetterAsksNothing() async {
        let search = SearchModel(source: SlowSource(), debounce: .zero)
        search.type("x")
        await search.settle()
        #expect(search.phase == .start)
    }

    @Test func withoutSuggestionsItSearches() async {
        let search = SearchModel(source: SlowSource(), debounce: .zero)
        search.type("du")
        await search.settle()
        #expect(search.phase == .results)
        #expect(search.recents.texts.isEmpty)
    }

    @Test func theLibraryDoesNotWaitForTheCatalogsOutside() async {
        let source = SlowSource(early: SearchResults(here: [film("own")], online: .asking))
        let search = SearchModel(source: source, debounce: .zero)
        search.search(for: "a")
        while search.phase != .results { await Task.yield() }
        #expect(search.results.here.map(\.id) == ["own"])
        #expect(search.results.online == .asking)
        await source.gate.open()
        await search.settle()
        #expect(search.results.here.map(\.id) == ["a"])
        #expect(search.results.online == .answered)
    }

    @Test func slowSuggestionsDoNotHoldUpTheSearch() async {
        let search = SearchModel(source: SlowSource(thinking: .seconds(60)), debounce: .zero, patience: .milliseconds(10))
        search.type("du")
        await search.settle()
        #expect(search.phase == .results)
    }

    @Test func unreachableIsSaid() async {
        let search = SearchModel(source: SlowSource(failure: .unreachable), debounce: .zero)
        search.search(for: "du")
        await search.settle()
        #expect(search.phase == .failed(.unreachable))
    }
}

struct RecentSearchesTests {
    private let root = FileManager.default.temporaryDirectory.appending(path: UUID().uuidString)

    @Test func newestFirstWithoutDoublesUpToTheLimit() {
        var recents = RecentSearches()
        for number in 1...12 { recents.add("t\(number)") }
        recents.add(" T5 ")
        recents.add("  ")
        #expect(recents.texts.count == RecentSearches.limit)
        #expect(Array(recents.texts.prefix(2)) == ["T5", "t12"])
        #expect(!recents.texts.contains("t5"))
    }

    @Test func keptPerAccountAndRemovedWithIt() {
        let (one, two) = (UUID(), UUID())
        var recents = RecentSearches(directory: AccountCache.directory(one, in: root))
        recents.add("Staubreiter")
        recents.add("Varnholm")
        recents.remove("Varnholm")
        #expect(RecentSearches(directory: AccountCache.directory(one, in: root)).texts == ["Staubreiter"])
        #expect(RecentSearches(directory: AccountCache.directory(two, in: root)).texts.isEmpty)
        AccountCache.remove(one, in: root)
        #expect(RecentSearches(directory: AccountCache.directory(one, in: root)).texts.isEmpty)
    }
}

/// The stub's answers are shared, so it runs in the serialized suite.
extension ServerStubTests {
    @Test func oneDeadCatalogDoesNotHideTheOthers() async throws {
        let client = ServerStub.client([
            "/api/v1/library": .init(body: #"{"items":[{"id":1,"mediaTypeId":1,"title":"Staubreiter","availableUnits":1}]}"#),
            "/api/v1/discover/search": .init(status: 500),
            "/api/v1/discover/catalog/search": .init(status: 500)
        ])
        var last: SearchResults?
        for try await found in ServerTitleSource(client: client).search("dune", kind: nil) { last = found }
        #expect(last?.here.map(\.id) == ["1"])
        #expect(last?.online == .silent)
    }

    @Test func theLibraryComesBeforeASlowCatalog() async throws {
        let client = ServerStub.client([
            "/api/v1/library": .init(body: #"{"items":[{"id":1,"mediaTypeId":1,"title":"Staubreiter","availableUnits":1}]}"#),
            "/api/v1/discover/search": .init(body: "[]", delay: 1),
            "/api/v1/discover/catalog/search": .init(body: "[]", delay: 1)
        ])
        var states: [SearchResults.Online] = []
        for try await found in ServerTitleSource(client: client).search("dune", kind: nil) {
            #expect(found.here.map(\.id) == ["1"])
            states.append(found.online)
        }
        #expect(states == [.asking, .answered])
    }
}
