import Foundation
import Observation

enum AppTab: Hashable { case start, library, watchlist, search }

/// What the player is opened with.
struct PlayRequest: Identifiable, Equatable {
    var title: Title
    /// Nil lets the player find the file.
    var assetID: Int64?

    var id: String { "\(title.id) \(assetID ?? 0)" }
}

enum Route: Hashable {
    case details(String)
    case requested
    case person(CastMember)
}

/// The titles of one source and everything the viewer does with them.
@MainActor @Observable
final class AppModel {
    /// How old the start page may be before coming back to the app loads it again.
    static let staleAfter: TimeInterval = 5 * 60

    let source: any TitleSource
    var tab = AppTab.start
    /// Every tab has its own stack of pages.
    var paths: [AppTab: [Route]] = [:]
    /// The stack of the tab on screen.
    var path: [Route] {
        get { paths[tab] ?? [] }
        set { paths[tab] = newValue }
    }
    var showsFilter = false
    var showsSettings = false
    /// The pages open in the settings.
    var settingsPath: [SettingsRoute] = []
    var playing: PlayRequest?
    /// Something to tell in an alert.
    var notice: String?
    var filter: TitleKind?
    private(set) var data = StartData()
    let library: TitleList
    let watchlist: TitleList
    let search: SearchModel
    /// The titles of the persons opened so far, so coming back shows them at once.
    @ObservationIgnored private var personLists: [String: TitleList] = [:]
    var watchlistView = WatchlistView.Choice.all
    /// Marks on their way to the server; a page read meanwhile does not undo them.
    @ObservationIgnored private var pendingMarks: [String: Bool] = [:]
    /// What was said about a title's heart after its cards were read; it counts before them.
    private(set) var knownFavorites: [String: Bool] = [:]
    /// The episode numbers of titles whose cards came without them.
    private(set) var episodeCounts: [String: EpisodeCount] = [:]
    @ObservationIgnored private var askedAbout: Set<String> = []
    /// Counts the viewer's changes of a heart, so an answer asked before one does not undo it.
    @ObservationIgnored private var heartChanges: [String: Int] = [:]
    /// The viewer's languages for the flags of a title; empty until the profile's choices are read.
    private(set) var viewerLanguages: [String] = []
    private(set) var libraryFilter = LibraryFilter()
    private(set) var details: [String: DetailsData] = [:]
    /// The essential load that failed last time.
    private(set) var failure: APIError?
    private(set) var hasLoaded = false
    /// The round each running title was last asked about, and how the asking went.
    @ObservationIgnored private var askedIn: [String: Int] = [:]
    @ObservationIgnored private var round = 0
    @ObservationIgnored private var failedRounds = 0
    /// Titles whose request the viewer is changing right now, and how many changes were started.
    @ObservationIgnored private var changing: Set<String> = []
    @ObservationIgnored private var changes = 0
    /// Titles that are done but stay in the list of requests; only the demo has one.
    private var extraRequested: [String] = []
    @ObservationIgnored private var lastLoad: Date?
    @ObservationIgnored private var loadTask: Task<Void, Never>?
    @ObservationIgnored var onUnauthorized: () -> Void = {}
    @ObservationIgnored var now: () -> Date = { .now }

    init(source: any TitleSource, recents: RecentSearches = RecentSearches()) {
        self.source = source
        search = SearchModel(source: source, recents: recents)
        let filter = LibraryFilter()
        library = TitleList { try await source.library(filter, page: $0) }
        watchlist = TitleList { try await source.watchlist(page: $0) }
        search.onUnauthorized = { [weak self] in self?.onUnauthorized() }
        for list in [library, watchlist] { connect(list) }
    }

    /// Ties a list to what the app knows.
    private func connect(_ list: TitleList) {
        list.onUnauthorized = { [weak self] in self?.onUnauthorized() }
        list.adjust = { [weak self] title in
            var title = title
            if let marked = self?.pendingMarks[title.id] { title.watchlisted = marked }
            return title
        }
    }

    func works(of person: String) -> TitleList {
        if let list = personLists[person] { return list }
        let source = source
        let list = TitleList { try await source.personWorks(person, page: $0) }
        connect(list)
        personLists[person] = list
        return list
    }

    /// Filled from the start, without loading: the demo screens.
    convenience init(demo: DemoSource) throws {
        self.init(source: demo)
        let snapshot = try demo.snapshot()
        data = snapshot.start
        details = snapshot.details
        hasLoaded = true
        extraRequested = ["neunlaternen"]
        viewerLanguages = ["de"]
        library.seed(demo.libraryPage(libraryFilter))
        watchlist.seed(demo.watchlistPage())
    }

    // MARK: Library

    func setLibraryFilter(_ filter: LibraryFilter) {
        guard filter != libraryFilter else { return }
        libraryFilter = filter
        let source = source
        library.restart { try await source.library(filter, page: $0) }
        Task { await library.loadIfNeeded() }
    }

    // MARK: Watchlist

    /// What is marked right now: unmarking takes a title out at once, and a refused change brings it back to its place.
    var watchlisted: [Title] { watchlist.titles.filter { $0.watchlisted != false } }

    /// The TV app's views of the list: the server has no such filter, and "requested" is the viewer's requests.
    var watchlistShown: [Title] {
        switch watchlistView {
        case .all: watchlisted
        case .here: watchlisted.filter { shown($0).state == .available }
        case .missing: watchlisted.filter { shown($0).state != .available }
        case .requested: data.requested
        }
    }

    // MARK: Search

    /// What the search page offers before anything is typed: the start page's Top 10.
    func popular(_ kind: TitleKind?) -> [Title] {
        (data.ranked ?? StartRows.topTen(data.feeds)).filter { StartRows.includes($0, kind) }
    }

    // MARK: Start

    var rows: [StartRow] { StartRows.build(data, filter: filter) }
    var hero: Title? { StartRows.hero(data, filter: filter) }
    var requestedList: [Title] { data.requested + extraRequested.compactMap { title($0) } }

    func loadIfNeeded() async {
        if !hasLoaded { await reload() }
    }

    func refreshIfStale() async {
        guard let lastLoad, now().timeIntervalSince(lastLoad) > Self.staleAfter else { return }
        await reload()
        for list in [library, watchlist] where list.hasLoaded { await list.reload() }
    }

    /// One load at a time; a second call waits for the running one.
    func reload() async {
        if let loadTask { return await loadTask.value }
        let task = Task { await load() }
        loadTask = task
        await task.value
        loadTask = nil
    }

    func loadViewerLanguages() async {
        // Without them a title only has no flags.
        guard let preferences = try? await source.settings.preferences() else { return }
        viewerLanguages = preferences.viewerLanguages(app: Texts.german ? "de" : "en")
    }

    private func load() async {
        if viewerLanguages.isEmpty { Task { await loadViewerLanguages() } }
        if data.layout == nil, let old = await source.remembered() { data = old }
        var failed: APIError?
        for await part in source.start() {
            if case .failed(let failing, let error) = part {
                if error == .unauthorized {
                    (failure, hasLoaded) = (error, true)
                    return onUnauthorized()
                }
                if failing.isEssential { failed = error }
                continue
            }
            data.apply(part)
        }
        failure = failed
        hasLoaded = true
        lastLoad = now()
        if failed == nil { await source.remember(data) }
        // What was asked before may be old now.
        let asked = askedAbout.union(knownFavorites.keys)
        if !asked.isEmpty { Task { await readPresence(of: asked.sorted()) } }
    }

    // MARK: What cards come without

    /// Discover answers carry no episode numbers and no hearts. Asked once per title, for a whole row or page in one
    /// question, and never waited for by the covers.
    @discardableResult
    func learn(about cards: [Title]) -> Task<Void, Never>? {
        let wanted = cards.filter { card in
            card.watchlisted == nil || (!card.isMovie && card.state == .available && card.episodes == nil)
        }
        let ids = Set(wanted.map(\.id)).subtracting(askedAbout).filter { (Int64($0) ?? 0) > 0 }
        guard !ids.isEmpty else { return nil }
        askedAbout.formUnion(ids)
        return Task { await readPresence(of: ids.sorted()) }
    }

    private func readPresence(of ids: [String]) async {
        let before = heartChanges
        do {
            let found = try await source.presence(of: ids)
            for (id, presence) in found {
                if let count = presence.episodes { episodeCounts[id] = count }
                if let marked = presence.watchlisted, pendingMarks[id] == nil, before[id] == heartChanges[id] {
                    knownFavorites[id] = marked
                }
            }
        } catch APIError.unauthorized {
            onUnauthorized()
        } catch {
            // The covers stay without.
        }
    }

    /// A card with the episode numbers that arrived for it.
    func counted(_ card: Title) -> Title {
        var title = card
        if !title.isMovie && title.episodes == nil { title.episodes = episodeCounts[card.id] }
        return title
    }

    // MARK: Titles

    /// The card of a title, with what its page knows better.
    func title(_ id: String) -> Title? {
        let card = firstCard(id)
        return details[id]?.merged(into: card) ?? card
    }

    /// The card as the first place that shows it has it.
    private func firstCard(_ id: String) -> Title? {
        func find(_ titles: [Title]) -> Title? { titles.first { $0.id == id } }
        if let card = find(data.all) { return card }
        for page in details.values {
            if let card = find(page.related) { return card }
        }
        let shown = [library.titles, watchlist.titles, search.results.all, search.suggestions]
        for titles in shown + personLists.values.map(\.titles) {
            if let card = find(titles) { return card }
        }
        return nil
    }

    /// A card of a grid with what its page and its request know better.
    func shown(_ card: Title) -> Title {
        var title = details[card.id]?.merged(into: card) ?? card
        if title.state != .available, let request = data.requested.first(where: { $0.id == card.id }) {
            title.state = request.state
            title.requestID = request.requestID
        }
        return title
    }

    /// Changes every copy of one title.
    private func update(_ id: String, _ change: (inout Title) -> Void) {
        data.update(id, change)
        library.update(id, change)
        watchlist.update(id, change)
        search.update(id, change)
        for list in personLists.values { list.update(id, change) }
    }

    func openDetails(_ id: String) async {
        for await part in source.details(id) {
            if case .unauthorized = part { return onUnauthorized() }
            details[id, default: DetailsData()].apply(part)
        }
    }

    // MARK: Requests on their way

    /// What is worth asking about: the title of the page on screen while it is on its way, else the viewer's requests.
    var runningRequests: [Title] {
        if case .details(let id)? = path.last, let title = title(id) {
            let ownRequest = data.requested.contains { $0.id == id }
            if title.state.isInProgress || (ownRequest && title.state == .requested) { return [title] }
        }
        return data.requested.filter { RequestPolling.isRunning($0.state) }
    }

    func followsRequests(active: Bool) -> Bool {
        RequestPolling.runs(active: active, covered: playing != nil || showsSettings, running: runningRequests.count)
    }

    /// The one loop of the app: asks about one title a round, until nothing is on its way; the caller cancels when
    /// nobody can see it.
    func followRequests() async {
        while !runningRequests.isEmpty {
            do {
                try await Task.sleep(for: RequestPolling.pause(after: failedRounds))
                guard let id = RequestPolling.next(runningRequests, asked: askedIn, round: round) else { return }
                askedIn[id] = round
                round += 1
                try await ask(about: id)
                failedRounds = 0
            } catch is CancellationError {
                return
            } catch APIError.unauthorized {
                return onUnauthorized()
            } catch {
                // Offline or a troubled server: the next rounds wait longer.
                failedRounds += 1
            }
        }
    }

    private func ask(about id: String) async throws {
        let before = changes
        let request = try await source.requestState(id)
        // What the viewer changed meanwhile is newer than this answer.
        guard before == changes, !changing.contains(id) else { return }
        apply(request, to: id)
        // A request that is gone or refused is no longer one of the viewer's.
        if request == nil || request?.kind == .rejected { data.requested.removeAll { $0.id == id } }
        // On its own: the loop may be cancelled now that this one has arrived.
        if request?.kind == .done { Task { await arrived(id) } }
    }

    /// A title is there now: its page and the start page's new titles show it.
    private func arrived(_ id: String) async {
        if details[id] != nil { await openDetails(id) }
        if let items = try? await source.recentlyAdded() {
            data.library = items
            await source.remember(data)
        }
    }

    private func apply(_ request: RequestState?, to id: String) {
        details[id]?.request = request
        details[id]?.head?.isRequested = request != nil && request?.kind != .rejected && request?.kind != .done
        let state = request?.titleState ?? .missing
        update(id) {
            if $0.state != .available { $0.state = state }
            $0.requestID = request?.id
        }
    }

    // MARK: Actions

    func tap(_ target: TapTarget, on title: Title) {
        switch TapRules.action(for: target, state: title.state) {
        case .play: play(title)
        case .details: path.append(.details(title.id))
        }
    }

    func play(_ title: Title, assetID: Int64? = nil) {
        playing = PlayRequest(title: title, assetID: assetID)
    }

    /// The player is gone: the new progress shows without loading everything again.
    func playbackClosed(_ id: String) async {
        if let items = try? await source.continueWatching() {
            data.continueItems = items
            await source.remember(data)
        }
        if details[id] != nil { await openDetails(id) }
    }

    func perform(_ item: MenuItem, on title: Title) {
        switch item {
        case .resume, .play: play(title)
        case .details: path.append(.details(title.id))
        case .watchlist: Task { await toggleWatchlist(title) }
        case .removeFromContinue: Task { await removeFromContinue(title) }
        case .load:
            // Which language, or to be told, is chosen on the page.
            switch title.state {
            case .notInLanguage, .nowhere: path.append(.details(title.id))
            default: Task { await load(title) }
            }
        case .cancelLoad: Task { await cancelLoad(title) }
        }
    }

    /// Whether the heart is filled; nil while nobody said. A change on its way comes first, then what was said last,
    /// then this card, the loaded favorites and any other card of the title.
    func favorite(of title: Title) -> Bool? {
        if let marked = pendingMarks[title.id] ?? knownFavorites[title.id] ?? title.watchlisted { return marked }
        let lists: [[Title]] = [watchlist.titles, library.titles, data.library, data.continueItems, search.results.all]
        for list in lists + personLists.values.map(\.titles) {
            if let marked = list.first(where: { $0.id == title.id })?.watchlisted { return marked }
        }
        return details[title.id]?.head?.title.watchlisted
    }

    func toggleWatchlist(_ title: Title) async {
        let id = title.id
        // What the viewer sees is what they flip.
        let was: Bool
        if let shown = favorite(of: title) {
            was = shown
        } else {
            // Nobody said yet, so the heart is an outline: a tap on it must never remove a favorite.
            do {
                if try await source.isWatchlisted(id) { return setWatchlisted(true, of: id) }
            } catch {
                return refused(error)
            }
            was = false
        }
        var card = self.title(id) ?? title
        card.watchlisted = true
        pendingMarks[id] = !was
        setWatchlisted(!was, of: id)
        if !was { watchlist.insert(card) }
        do {
            try await source.setWatchlisted(id, !was)
            pendingMarks[id] = nil
            if was { watchlist.serverLostOne() }
        } catch {
            pendingMarks[id] = nil
            setWatchlisted(was, of: id)
            refused(error)
        }
    }

    private func setWatchlisted(_ value: Bool, of id: String) {
        knownFavorites[id] = value
        heartChanges[id, default: 0] += 1
        update(id) { $0.watchlisted = value }
        details[id]?.head?.title.watchlisted = value
    }

    func removeFromContinue(_ title: Title) async {
        guard let index = data.continueItems.firstIndex(where: { $0.id == title.id }) else { return }
        let item = data.continueItems.remove(at: index)
        do {
            try await source.removeFromContinue(title.id)
        } catch {
            data.continueItems.insert(item, at: min(index, data.continueItems.count))
            refused(error)
        }
    }

    func load(_ title: Title) async {
        await ask(for: title, state: .searching) { try await self.source.request(title.id) }
    }

    func chooseLanguage(_ code: String, for title: Title) async {
        await changeRequest(of: title) { try await self.source.changeLanguage(request: $0, to: code) }
    }

    func notify(_ title: Title) async {
        await changeRequest(of: title) { try await self.source.keepSearching(request: $0) }
    }

    /// Changes the viewer's request. "Not found" comes from a server's request, which has a number; only the demo's has
    /// none. Should one be missing all the same, it is read or made first: plain loading would lose the choice.
    private func changeRequest(of title: Title, _ change: (Int64) async throws -> Void) async {
        let known = title.requestID ?? details[title.id]?.request?.id
        await ask(for: title, state: .searching) {
            do {
                if let known { return try await change(known) }
                try await change(try await self.openRequest(title.id))
            } catch is CancellationError {
                // The demo has no request to read.
            }
        }
    }

    /// The number of the running request, made if there is none.
    private func openRequest(_ id: String) async throws -> Int64 {
        if let found = try await source.requestState(id), found.kind != .done, found.kind != .rejected, let number = found.id {
            return number
        }
        try await source.request(id)
        guard let number = try await source.requestState(id)?.id else { throw APIError.invalidResponse }
        return number
    }

    /// Shows the new state at once and goes back when the server refuses.
    private func ask(for title: Title, state: TitleState, _ call: () async throws -> Void) async {
        let id = title.id
        let before = (data: data.requested, page: details[id]?.request, state: title.state)
        changes += 1
        changing.insert(id)
        defer { changing.remove(id) }
        details[id]?.request = RequestState(id: before.page?.id, kind: .searching)
        update(id) { $0.state = state }
        if !data.requested.contains(where: { $0.id == id }) {
            var card = title
            card.state = state
            data.requested.insert(card, at: 0)
        }
        do {
            try await call()
        } catch {
            details[id]?.request = before.page
            data.requested = before.data
            update(id) { $0.state = before.state }
            return refused(error)
        }
        if let request = try? await source.requestState(id) { apply(request, to: id) }
    }

    func cancelLoad(_ title: Title) async {
        let id = title.id
        changes += 1
        changing.insert(id)
        defer { changing.remove(id) }
        var request = title.requestID ?? details[id]?.request?.id
        let before = (requested: data.requested, page: details[id], state: title.state)
        data.requested.removeAll { $0.id == id }
        update(id) { $0.state = .missing }
        details[id]?.request = nil
        details[id]?.head?.isRequested = false
        do {
            if request == nil { request = try await source.requestState(id)?.id }
            if let request { try await source.withdraw(request: request) }
        } catch is CancellationError {
            // The demo has no request to read.
        } catch {
            data.requested = before.requested
            update(id) { $0.state = before.state }
            details[id]?.request = before.page?.request
            details[id]?.head?.isRequested = before.page?.head?.isRequested ?? false
            refused(error)
        }
    }

    private func refused(_ error: Error) {
        if error as? APIError == .unauthorized { return onUnauthorized() }
        if !(error is CancellationError) { notice = Texts.actionFailed }
    }
}
