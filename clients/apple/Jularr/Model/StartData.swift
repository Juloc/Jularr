/// Which rows the start page has and in what order.
enum StartLayout: Codable, Sendable, Equatable {
    struct ServerRow: Codable, Sendable, Equatable {
        let kind: String
        let title: String
        var scopeSlug: String?
        var feedTypeID: Int?
    }

    /// The server's own list.
    case server([ServerRow])
    /// The home shelf ids of a server without that list.
    case shelves([Int])

    static let shelfContinue = 1, shelfRecent = 4, shelfDiscover = 5
    static let defaultShelves = [shelfContinue, shelfRecent, shelfDiscover]
}

struct Feed: Codable, Sendable, Equatable {
    let scope: String
    let feedType: Int
    var isMovie: Bool
    var isAnime: Bool
    var cards: [Title]
    var key: String { "\(scope):\(feedType)" }
}

/// Everything the start page is built from.
struct StartData: Codable, Sendable, Equatable {
    var layout: StartLayout?
    var library: [Title] = []
    var continueItems: [Title] = []
    var requested: [Title] = []
    var feeds: [Feed] = []
    /// One list per type of the profile's own "for you" row.
    var taste: [[Title]] = []
    /// A ready Top 10 and hero, which only the demo has.
    var ranked: [Title]?
    var featured: Title?

    /// Changes every copy of one title.
    mutating func update(_ id: String, _ change: (inout Title) -> Void) {
        Self.change(&library, id, change)
        Self.change(&continueItems, id, change)
        Self.change(&requested, id, change)
        for index in feeds.indices { Self.change(&feeds[index].cards, id, change) }
        for index in taste.indices { Self.change(&taste[index], id, change) }
        if ranked != nil { Self.change(&ranked!, id, change) }
        if featured?.id == id { change(&featured!) }
    }

    private static func change(_ list: inout [Title], _ id: String, _ change: (inout Title) -> Void) {
        for index in list.indices where list[index].id == id { change(&list[index]) }
    }

    var all: [Title] {
        requested + continueItems + library + feeds.flatMap(\.cards) + taste.flatMap { $0 } + (ranked ?? []) + (featured.map { [$0] } ?? [])
    }
}

/// The words of a row are chosen by the view.
enum RowTitle: Equatable, Sendable {
    case server(String)
    case continueWatching, requested, topTen, forYou, recent, series, movies
    case feed(type: Int, isMovie: Bool, isAnime: Bool)
}

struct StartRow: Identifiable, Equatable, Sendable {
    enum Style: Sendable { case wide, poster, ranked }

    let id: String
    var title: RowTitle
    var style = Style.poster
    var cards: [Title]

    var place: CoverPlace {
        switch id {
        case "continue": .continueWatching
        case "requested": .requested
        case "top-ten": .topTen
        // Recently added and the library's films and series.
        case "recent", "series", "movies": .library
        default: .discover
        }
    }
}

/// The same rows as the TV app, from whatever is known.
enum StartRows {
    static let recentCount = 20, forYouCount = 20, topTenCount = 10, topTenMinimum = 5, heroCount = 6, heroForYou = 4
    static let trending = 1

    static func build(_ source: StartData, filter: TitleKind? = nil) -> [StartRow] {
        guard let layout = source.layout else { return [] }
        let data = marked(source)
        let keep = { includes($0, filter) }
        let library = data.library.filter(keep)
        let movies = library.filter(\.isMovie), series = library.filter { !$0.isMovie }
        let feeds = data.feeds.map { feed in
            var feed = feed
            feed.cards = feed.cards.filter(keep)
            return feed
        }

        var rows: [StartRow] = []
        let continueTitle: RowTitle? = switch layout {
        case .server(let server): server.first { $0.kind == "continue" }.map { .server($0.title) }
        case .shelves(let order): order.contains(StartLayout.shelfContinue) ? .continueWatching : nil
        }
        if let continueTitle {
            rows.append(StartRow(id: "continue", title: continueTitle, style: .wide, cards: data.continueItems.filter(keep)))
        }
        rows.append(StartRow(id: "requested", title: .requested, cards: data.requested.filter(keep)))
        let ranked = data.ranked?.filter(keep) ?? topTen(feeds)
        rows.append(StartRow(id: "top-ten", title: .topTen, style: .ranked,
                             cards: data.ranked != nil || ranked.count >= topTenMinimum ? ranked : []))
        rows.append(StartRow(id: "for-you", title: .forYou, cards: forYou(data.taste, keep: keep)))

        let recent = StartRow(id: "recent", title: .recent, cards: Array(library.prefix(recentCount)))
        let seriesRow = StartRow(id: "series", title: .series, cards: series)
        let moviesRow = StartRow(id: "movies", title: .movies, cards: movies)

        func row(of feed: Feed, title: RowTitle) -> StartRow { StartRow(id: "discover:\(feed.key)", title: title, cards: feed.cards) }

        switch layout {
        case .server(let server):
            for entry in server {
                let title = RowTitle.server(entry.title)
                switch entry.kind {
                case "recent": rows.append(renamed(recent, title))
                case "series": rows.append(renamed(seriesRow, title))
                case "movies": rows.append(renamed(moviesRow, title))
                case "discover":
                    if let feed = feeds.first(where: { $0.scope == entry.scopeSlug && $0.feedType == entry.feedTypeID }) {
                        rows.append(row(of: feed, title: title))
                    }
                default: break
                }
            }
        case .shelves(let order):
            for shelf in order {
                if shelf == StartLayout.shelfRecent { rows.append(recent) }
                if shelf == StartLayout.shelfDiscover {
                    rows += feeds.map { row(of: $0, title: .feed(type: $0.feedType, isMovie: $0.isMovie, isAnime: $0.isAnime)) }
                }
            }
            // The demo has no library split.
            if data.ranked == nil { rows += [seriesRow, moviesRow] }
        }
        return rows.filter { !$0.cards.isEmpty }
    }

    /// For-you titles first, then trending ones, only those with a backdrop and an overview; else the first title there is.
    static func hero(_ source: StartData, filter: TitleKind? = nil) -> Title? {
        if let featured = source.featured { return featured }
        let data = marked(source)
        let keep = { includes($0, filter) }
        let mine = forYou(data.taste, keep: keep)
        let top = topTen(data.feeds.map { feed in
            var feed = feed
            feed.cards = feed.cards.filter(keep)
            return feed
        })
        func fits(_ title: Title) -> Bool { title.backdropURL != nil && !(title.overview ?? "").isEmpty }
        let picked = distinct(Array(mine.filter(fits).prefix(heroForYou)) + top.filter(fits))
        return picked.first ?? mine.first ?? top.first ?? build(source, filter: filter).first?.cards.first
    }

    static func includes(_ title: Title, _ filter: TitleKind?) -> Bool {
        switch filter {
        case nil: true
        case .anime?: title.kind == .anime
        case .series?: !title.isMovie
        case .movie?: title.isMovie
        }
    }

    /// Films and series of the trending lists in turn, without doubles.
    static func topTen(_ feeds: [Feed]) -> [Title] {
        let trendingFeeds = feeds.filter { $0.feedType == trending }
        let movies = trendingFeeds.filter(\.isMovie).flatMap(\.cards)
        let others = trendingFeeds.filter { !$0.isMovie }.flatMap(\.cards)
        return Array(distinct(interleave([movies, others])).prefix(topTenCount))
    }

    static func forYou(_ taste: [[Title]], keep: (Title) -> Bool) -> [Title] {
        Array(distinct(interleave(taste.map { $0.filter(keep) })).prefix(forYouCount))
    }

    static func interleave<Element>(_ lists: [[Element]]) -> [Element] {
        let longest = lists.map(\.count).max() ?? 0
        return (0..<longest).flatMap { index in lists.compactMap { $0.indices.contains(index) ? $0[index] : nil } }
    }

    static func distinctCodes(_ codes: [String]) -> [String] {
        var seen: Set<String> = []
        return codes.filter { seen.insert($0).inserted }
    }

    static func distinct(_ titles: [Title]) -> [Title] {
        var seen: Set<String> = []
        return titles.filter { seen.insert($0.id).inserted }
    }

    private static func renamed(_ row: StartRow, _ title: RowTitle) -> StartRow {
        var row = row
        row.title = title
        return row
    }

    /// A title that is not here shows its request wherever it stands, and takes the languages of its library card.
    private static func marked(_ data: StartData) -> StartData {
        var data = data
        let requested = Dictionary(data.requested.map { ($0.id, $0) }) { first, _ in first }
        let known = Dictionary(data.library.map { ($0.id, $0) }) { first, _ in first }
        func mark(_ title: Title) -> Title {
            var title = title
            if title.languages.isEmpty, let own = known[title.id] { title.languages = own.languages }
            if title.subtitleLanguages == nil { title.subtitleLanguages = known[title.id]?.subtitleLanguages }
            if title.state != .available, let request = requested[title.id] {
                title.state = request.state
                title.requestID = request.requestID
            }
            return title
        }
        data.library = data.library.map(mark)
        data.taste = data.taste.map { $0.map(mark) }
        data.feeds = data.feeds.map { feed in
            var feed = feed
            feed.cards = feed.cards.map(mark)
            return feed
        }
        return data
    }
}
