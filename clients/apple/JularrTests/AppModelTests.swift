import Foundation
import Testing
@testable import Jularr

/// Gives the rows it was made with and refuses every change.
private struct RefusingSource: TitleSource {
    var error = APIError.forbidden
    var playback: any PlaybackSource { DemoPlayback() }
    var settings: any SettingsSource { DemoSettings() }
    func personWorks(_ id: String, page: Int) async throws -> TitlePage { TitlePage(titles: [], hasMore: false) }
    var title = Title(id: "1", name: "A", kind: .movie, isMovie: true, state: .missing, watchlisted: false)
    var continuing = Title(id: "2", name: "B", kind: .movie, isMovie: true, state: .available)

    func remembered() async -> StartData? { nil }
    func remember(_ data: StartData) async {}
    func start() -> AsyncStream<StartPart> {
        AsyncStream { output in
            output.yield(.layout(.shelves(StartLayout.defaultShelves)))
            output.yield(.library([title]))
            output.yield(.continueItems([continuing]))
            output.finish()
        }
    }
    func details(_ id: String) -> AsyncStream<DetailsPart> { AsyncStream { $0.finish() } }
    func isWatchlisted(_ id: String) async throws -> Bool { false }
    func setWatchlisted(_ id: String, _ watchlisted: Bool) async throws { throw error }
    func removeFromContinue(_ id: String) async throws { throw error }
    func request(_ id: String) async throws { throw error }
    func changeLanguage(request: Int64, to language: String) async throws { throw error }
    func keepSearching(request: Int64) async throws { throw error }
    func withdraw(request: Int64) async throws { throw error }
    func requestState(_ id: String) async throws -> RequestState? { nil }
}

@MainActor
struct RollbackTests {
    private let source = RefusingSource()

    private func loaded() async -> AppModel {
        let model = AppModel(source: source)
        await model.reload()
        return model
    }

    @Test func watchlist() async {
        let model = await loaded()
        await model.toggleWatchlist(source.title)
        #expect(model.title("1")?.watchlisted == false)
        #expect(model.notice == Texts.actionFailed)
    }

    @Test func load() async {
        let model = await loaded()
        await model.load(source.title)
        #expect(model.title("1")?.state == .missing)
        #expect(model.data.requested.isEmpty)
        #expect(model.notice != nil)
    }

    @Test func removeFromContinue() async {
        let model = await loaded()
        await model.removeFromContinue(source.continuing)
        #expect(model.data.continueItems.map(\.id) == ["2"])
    }

    @Test func signedOutIsReported() async {
        var refusing = source
        refusing.error = .unauthorized
        let model = AppModel(source: refusing)
        var reported = false
        model.onUnauthorized = { reported = true }
        await model.reload()
        await model.load(refusing.title)
        #expect(reported)
    }

    @Test func theCoverPlaysAndTheTextOpensThePage() async {
        let model = await loaded()
        model.tap(.cover, on: source.continuing)
        #expect(model.playing?.title.id == "2")
        #expect(model.path.isEmpty)
        model.tap(.text, on: source.continuing)
        #expect(model.path == [.details("2")])
    }
}

extension RefusingSource {
    func library(_ filter: LibraryFilter, page: Int) async throws -> TitlePage { TitlePage(titles: [title], hasMore: false) }
    func libraryOptions(_ kind: TitleKind?) async throws -> FilterOptions { FilterOptions() }
}

extension RefusingSource {
    func watchlist(page: Int) async throws -> TitlePage {
        var marked = title
        marked.watchlisted = true
        var other = continuing
        other.watchlisted = true
        return TitlePage(titles: [marked, other], hasMore: false)
    }
}

@MainActor
struct WatchlistSyncTests {
    @Test func aRefusedUnmarkBringsTheTitleBackToItsPlace() async {
        let model = AppModel(source: RefusingSource())
        await model.reload()
        await model.watchlist.loadIfNeeded()
        await model.toggleWatchlist(model.watchlisted[0])
        #expect(model.watchlisted.map(\.id) == ["1", "2"])
        #expect(model.notice == Texts.actionFailed)
    }

    @Test func markingAndUnmarkingElsewhereReachTheList() async throws {
        let model = try AppModel(demo: DemoSource())
        let varnholm = try #require(model.title("varnholm"))
        await model.toggleWatchlist(varnholm)
        #expect(model.watchlisted.first?.id == "varnholm")
        #expect(model.title("varnholm")?.watchlisted == true)
        await model.toggleWatchlist(try #require(model.title("varnholm")))
        #expect(!model.watchlisted.contains { $0.id == "varnholm" })
        await model.toggleWatchlist(try #require(model.title("yunasbriefe")))
        #expect(!model.watchlisted.contains { $0.id == "yunasbriefe" })
        #expect(model.library.titles.first { $0.id == "yunasbriefe" }?.watchlisted == false)
    }

    @Test func theViewsSplitTheList() throws {
        let model = try AppModel(demo: DemoSource())
        model.watchlistView = .here
        #expect(model.watchlistShown.allSatisfy { model.shown($0).state == .available })
        model.watchlistView = .missing
        #expect(model.watchlistShown.allSatisfy { model.shown($0).state != .available })
        model.watchlistView = .requested
        #expect(model.watchlistShown == model.data.requested)
    }
}

extension RefusingSource {
    func suggestions(_ text: String, kind: TitleKind?) async throws -> [Title] { [] }
    func search(_ text: String, kind: TitleKind?) -> AsyncThrowingStream<SearchResults, any Error> {
        AsyncThrowingStream { $0.finish() }
    }
}
