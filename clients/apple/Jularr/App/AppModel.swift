import SwiftUI

enum Route: Hashable {
    case details(String)
    case requested
}

@MainActor @Observable
final class AppModel {
    private(set) var catalog: Catalog
    var path: [Route] = []
    var playing: Title?
    var watchlist: Set<String> = []
    private(set) var continueIDs: [String]
    private(set) var requestedIDs: [String]
    private let byID: [String: Int]

    init(catalog: Catalog) {
        self.catalog = catalog
        continueIDs = catalog.continueWatching
        requestedIDs = catalog.requested
        byID = Dictionary(uniqueKeysWithValues: catalog.titles.enumerated().map { ($1.id, $0) })
    }

    func title(_ id: String) -> Title { catalog.titles[byID[id] ?? 0] }
    func titles(_ ids: [String]) -> [Title] { ids.map(title) }

    func tap(_ target: TapTarget, on title: Title) {
        switch TapRules.action(for: target, state: title.state) {
        case .play: playing = title
        case .details: path.append(.details(title.id))
        }
    }

    func perform(_ item: MenuItem, on title: Title) {
        switch item {
        case .resume, .play: playing = title
        case .details: path.append(.details(title.id))
        case .watchlist: toggleWatchlist(title)
        case .removeFromContinue: continueIDs.removeAll { $0 == title.id }
        case .load: load(title)
        case .cancelLoad: cancel(title)
        }
    }

    func toggleWatchlist(_ title: Title) {
        if watchlist.remove(title.id) == nil { watchlist.insert(title.id) }
    }

    func load(_ title: Title) {
        set(.searching, for: title)
        if !requestedIDs.contains(title.id) { requestedIDs.insert(title.id, at: 0) }
    }

    func cancel(_ title: Title) {
        set(.missing, for: title)
        requestedIDs.removeAll { $0 == title.id }
    }

    private func set(_ state: TitleState, for title: Title) {
        var titles = catalog.titles
        titles[byID[title.id] ?? 0].state = state
        catalog = Catalog(hero: catalog.hero, continueWatching: catalog.continueWatching, requested: catalog.requested,
                          topTen: catalog.topTen, recentlyAdded: catalog.recentlyAdded, related: catalog.related, titles: titles)
    }
}
