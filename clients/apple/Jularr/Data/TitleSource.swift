/// The loads of the start page; only these three leave it empty when they fail.
enum StartSource: Sendable {
    case layout, library, continueWatching, requested, taste, feeds

    var isEssential: Bool { self == .layout || self == .library || self == .continueWatching }
}

/// One piece of the start page as it arrives.
enum StartPart: Sendable {
    case layout(StartLayout)
    case library([Title])
    case continueItems([Title])
    case requested([Title])
    case taste([[Title]])
    /// A partial answer only adds or replaces; the final one drops feeds that are gone, but keeps the `failed` ones.
    case feeds([Feed], final: Bool, failed: Set<String>)
    case failed(StartSource, APIError)
}

extension StartData {
    mutating func apply(_ part: StartPart) {
        switch part {
        case .layout(let value): layout = value
        case .library(let value): library = value
        case .continueItems(let value): continueItems = value
        case .requested(let value): requested = value
        case .taste(let value): taste = value
        case .feeds(let incoming, let final, let failed):
            if final {
                feeds = incoming + feeds.filter { old in failed.contains(old.key) && !incoming.contains { $0.key == old.key } }
            } else {
                let known = feeds.map { old in incoming.first { $0.key == old.key } ?? old }
                feeds = known + incoming.filter { new in !feeds.contains { $0.key == new.key } }
            }
        case .failed: break
        }
    }
}

/// Where titles come from: the demo data or the account's server.
protocol TitleSource: Sendable {
    var playback: any PlaybackSource { get }
    var settings: any SettingsSource { get }
    /// Continue Watching as it is now; nil where playing changes nothing.
    func continueWatching() async throws -> [Title]?
    /// The library's part of the start page as it is now; nil where nothing arrives.
    func recentlyAdded() async throws -> [Title]?

    /// What was shown last time.
    func remembered() async -> StartData?
    func remember(_ data: StartData) async

    func start() -> AsyncStream<StartPart>
    func details(_ id: String) -> AsyncStream<DetailsPart>

    func library(_ filter: LibraryFilter, page: Int) async throws -> TitlePage
    func libraryOptions(_ kind: TitleKind?) async throws -> FilterOptions
    /// Newest first, in the library or not.
    func watchlist(page: Int) async throws -> TitlePage
    /// Every title a person is credited for, oldest first.
    func personWorks(_ id: String, page: Int) async throws -> TitlePage
    /// Titles while typing; empty where the server has nothing to suggest.
    func suggestions(_ text: String, kind: TitleKind?) async throws -> [Title]
    /// The library's hits as soon as they are known, then everything. Only the last answer is complete.
    func search(_ text: String, kind: TitleKind?) -> AsyncThrowingStream<SearchResults, any Error>
    /// The further pages of a search.
    func moreResults(_ text: String, kind: TitleKind?, at pages: SearchPages) async throws -> MoreResults

    /// Episode numbers and hearts of titles whose cards came without. A title left out stays unknown.
    func presence(of ids: [String]) async throws -> [String: WorkPresence]

    func isWatchlisted(_ id: String) async throws -> Bool
    func setWatchlisted(_ id: String, _ watchlisted: Bool) async throws
    func removeFromContinue(_ id: String) async throws
    /// Asks for the title in the viewer's language.
    func request(_ id: String) async throws
    func changeLanguage(request: Int64, to language: String) async throws
    func keepSearching(request: Int64) async throws
    func withdraw(request: Int64) async throws
    /// Nil when there is no request.
    func requestState(_ id: String) async throws -> RequestState?
}

extension TitleSource {
    func continueWatching() async throws -> [Title]? { nil }
    func recentlyAdded() async throws -> [Title]? { nil }
    func presence(of ids: [String]) async throws -> [String: WorkPresence] { [:] }
    func moreResults(_ text: String, kind: TitleKind?, at pages: SearchPages) async throws -> MoreResults {
        MoreResults(next: SearchPages())
    }
}
