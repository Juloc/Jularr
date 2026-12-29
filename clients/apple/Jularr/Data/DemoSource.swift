import Foundation

/// The demo data, for the picture tests and as a preview. Every change succeeds and stays on the device.
struct DemoSource: TitleSource {
    /// Makes the settings pages empty or failing, for their pictures.
    var trouble: DemoSettings.Trouble?

    var playback: any PlaybackSource { DemoPlayback() }
    var settings: any SettingsSource { DemoSettings(trouble: trouble) }

    /// The demo's person pages: a few titles, or the state their id asks for.
    func personWorks(_ id: String, page: Int) async throws -> TitlePage {
        switch id {
        case "demo-loading": try await Task.sleep(for: .seconds(600))
        case "demo-error": throw APIError.unreachable
        case "demo-empty": return TitlePage(titles: [], hasMore: false)
        default: break
        }
        let titles = (try? catalog().titles) ?? []
        let shown = ["umlaufbahn", "yunasbriefe", "kupferwald", "tarnbucht", "moorgaenger", "glasinsel"]
        return TitlePage(titles: shown.compactMap { id in titles.first { $0.id == id } }, hasMore: false)
    }

    func catalog() throws -> Catalog {
        guard let url = Bundle.main.url(forResource: "demo", withExtension: "json") else {
            throw CocoaError(.fileNoSuchFile)
        }
        var catalog = try Catalog.parse(Data(contentsOf: url))
        for index in catalog.titles.indices where Self.marked.contains(catalog.titles[index].id) {
            catalog.titles[index].watchlisted = true
        }
        return catalog
    }

    /// Everything at once, so a demo screen is complete from the first frame.
    func snapshot() throws -> (start: StartData, details: [String: DetailsData]) {
        let catalog = try catalog()
        let byID = Dictionary(uniqueKeysWithValues: catalog.titles.map { ($0.id, $0) })
        func titles(_ ids: [String]) -> [Title] { ids.compactMap { byID[$0] } }

        let start = StartData(layout: .shelves([StartLayout.shelfContinue, StartLayout.shelfRecent]),
                              library: titles(catalog.recentlyAdded), continueItems: titles(catalog.continueWatching),
                              requested: titles(catalog.requested), ranked: titles(catalog.topTen), featured: byID[catalog.hero])
        let related = titles(catalog.related)
        let details = Dictionary(uniqueKeysWithValues: catalog.titles.map { title in
            (title.id, Self.details(of: title, extra: catalog.extras[title.id], related: related.filter { $0.id != title.id }))
        })
        return (start, details)
    }

    /// The same parts a server would send, so the demo pages follow the same rules.
    private static func details(of title: Title, extra: Catalog.Extra?, related: [Title]) -> DetailsData {
        let there = title.state == .available
        var data = DetailsData(head: WorkHead(title: title, runtimeMinutes: extra?.runtimeMinutes, seemsAvailable: there,
                                              isRequestable: true, isRequested: false))
        let request: RequestState? = switch title.state {
        case .searching: RequestState(kind: .searching)
        case .downloading(let percent): RequestState(kind: .downloading, percent: percent)
        case .notInLanguage(let language, let offered): RequestState(kind: .notFound, language: language, found: offered)
        case .nowhere: RequestState(kind: .notFound)
        default: nil
        }
        data.request = request
        let episodes = extra?.episodes ?? []
        if !episodes.isEmpty {
            data.seasons = Set(episodes.map(\.season)).sorted().map { number in
                Season(number: number, episodes: episodes.filter { $0.season == number }.map { episode in
                    var episode = episode
                    episode.isPlayable = there
                    return episode
                })
            }
        }
        data.cast = (extra?.cast ?? []).map { CastMember(id: $0, name: $0, roleID: PersonRole.actor.rawValue) }
        data.related = related
        data.resume = title.resume.map { WorkResume(resume: $0) }
        return data
    }

    private static let genres = ["yunasbriefe": "Fantasy", "staubreiter": "Action", "nudelladen": "Komödie", "moorgaenger": "Drama",
                                 "kopierraum": "Komödie", "kraehenstein": "Drama", "glasinsel": "Fantasy", "funkenschmiede": "Action"]

    /// Everything there is to watch, narrowed and ordered as the server would.
    func libraryPage(_ filter: LibraryFilter) -> TitlePage {
        var titles = ((try? catalog().titles) ?? []).filter { title in
            title.state == .available && StartRows.includes(title, filter.kind)
                && (filter.genre == nil || Self.genres[title.id] == filter.genre)
                && (filter.language.map { title.languages.contains($0.code) } ?? true)
                && (filter.seen != .watched || title.resume != nil) && (filter.seen != .unwatched || title.resume == nil)
        }
        switch filter.sort {
        case .added: break
        case .title: titles.sort { $0.name < $1.name }
        case .year: titles.sort { ($0.year ?? 0) > ($1.year ?? 0) }
        }
        return TitlePage(titles: titles, hasMore: false)
    }

    private static let marked = ["umlaufbahn", "letztefaehre", "yunasbriefe", "morgenwind", "kupferwald", "moorgaenger", "tarnbucht", "funkenschmiede", "rotemasken"]

    func watchlistPage() -> TitlePage {
        let titles = (try? catalog().titles) ?? []
        return TitlePage(titles: Self.marked.compactMap { id in titles.first { $0.id == id } }, hasMore: false)
    }

    func watchlist(page: Int) async throws -> TitlePage { watchlistPage() }

    /// Every demo title whose name has the text.
    func searchResults(_ text: String, kind: TitleKind?) -> SearchResults {
        let titles = ((try? catalog().titles) ?? []).filter { StartRows.includes($0, kind) && $0.name.localizedCaseInsensitiveContains(text) }
        return SearchOrder.join(library: titles.filter { $0.state == .available }, outside: [titles.filter { $0.state != .available }])
    }

    func suggestions(_ text: String, kind: TitleKind?) async throws -> [Title] { searchResults(text, kind: kind).all }
    func search(_ text: String, kind: TitleKind?) -> AsyncThrowingStream<SearchResults, any Error> {
        AsyncThrowingStream { output in
            output.yield(searchResults(text, kind: kind))
            output.finish()
        }
    }

    var options: FilterOptions {
        FilterOptions(genres: Set(Self.genres.values).sorted(), languages: LanguageChoice.group(["de", "en", "ja"]))
    }

    func library(_ filter: LibraryFilter, page: Int) async throws -> TitlePage { libraryPage(filter) }
    func libraryOptions(_ kind: TitleKind?) async throws -> FilterOptions { options }

    func remembered() async -> StartData? { nil }
    func remember(_ data: StartData) async {}
    func start() -> AsyncStream<StartPart> { AsyncStream { $0.finish() } }
    func details(_ id: String) -> AsyncStream<DetailsPart> { AsyncStream { $0.finish() } }
    func isWatchlisted(_ id: String) async throws -> Bool { false }
    func setWatchlisted(_ id: String, _ watchlisted: Bool) async throws {}
    func removeFromContinue(_ id: String) async throws {}
    func request(_ id: String) async throws {}
    func changeLanguage(request: Int64, to language: String) async throws {}
    func keepSearching(request: Int64) async throws {}
    func withdraw(request: Int64) async throws {}
    func requestState(_ id: String) async throws -> RequestState? { throw CancellationError() }
}
