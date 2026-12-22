import Foundation

struct Catalog: Sendable {
    let hero: String
    let continueWatching: [String]
    let requested: [String]
    let topTen: [String]
    let recentlyAdded: [String]
    let related: [String]
    let titles: [Title]
}

enum CatalogError: Error, Equatable { case unknownState(String), unknownTitle(String) }

extension Catalog {
    private struct File: Decodable {
        let hero: String
        let continueWatching, requested, topTen, recentlyAdded, related: [String]
        let titles: [Entry]
    }

    private struct Entry: Decodable {
        let id, title, state, poster, backdrop, overview: String
        let year: Int
        let rating: Double
        let kind: TitleKind
        let languages: [String]
        let percent, runtimeMinutes, seasons: Int?
        let episodes: [Episode]?
        let cast: [String]?
        let resume: Resume?
    }

    static func parse(_ data: Data) throws -> Catalog {
        let file = try JSONDecoder().decode(File.self, from: data)
        let titles = try file.titles.map { entry in
            Title(id: entry.id, name: entry.title, year: entry.year, rating: entry.rating, kind: entry.kind,
                  state: try state(entry.state, percent: entry.percent), posterPath: entry.poster,
                  backdropPath: entry.backdrop, languages: entry.languages, overview: entry.overview,
                  runtimeMinutes: entry.runtimeMinutes, seasons: entry.seasons, episodes: entry.episodes ?? [],
                  cast: entry.cast ?? [], resume: entry.resume)
        }
        let known = Set(titles.map(\.id))
        let used = [file.hero] + file.continueWatching + file.requested + file.topTen + file.recentlyAdded + file.related
        if let unknown = used.first(where: { !known.contains($0) }) { throw CatalogError.unknownTitle(unknown) }
        return Catalog(hero: file.hero, continueWatching: file.continueWatching, requested: file.requested,
                       topTen: file.topTen, recentlyAdded: file.recentlyAdded, related: file.related, titles: titles)
    }

    private static func state(_ name: String, percent: Int?) throws -> TitleState {
        switch name {
        case "available": .available
        case "missing": .missing
        case "searching": .searching
        case "downloading": .downloading(percent: min(100, max(0, percent ?? 0)))
        case "notGerman": .notGerman
        case "nowhere": .nowhere
        default: throw CatalogError.unknownState(name)
        }
    }
}
