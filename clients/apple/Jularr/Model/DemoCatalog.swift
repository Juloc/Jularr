import Foundation

struct Catalog: Sendable {
    /// What only the details page shows.
    struct Extra: Sendable {
        var runtimeMinutes: Int?
        var seasonCount: Int?
        var episodes: [Episode]
        var cast: [String]
    }

    let hero: String
    let continueWatching: [String]
    let requested: [String]
    let topTen: [String]
    let recentlyAdded: [String]
    let related: [String]
    var titles: [Title]
    let extras: [String: Extra]
}

enum CatalogError: Error, Equatable { case unknownState(String), unknownTitle(String) }

extension Catalog {
    private struct File: Decodable {
        let hero: String
        let continueWatching, requested, topTen, recentlyAdded, related: [String]
        let titles: [Entry]
    }

    private struct DemoEpisode: Decodable {
        let season, number, minutes: Int
        let name: String
        let progress: Double
    }

    private struct Entry: Decodable {
        let id, title, state, overview: String
        let year: Int
        let rating: Double
        /// What its drawn pictures show, and in which colour.
        let motif: DemoArt.Motif
        let hue: Double
        let kind: TitleKind
        let languages: [String]
        let percent, runtimeMinutes, seasons: Int?
        /// Episodes of a series that is only partly there.
        let here, total: Int?
        let subtitles: [String]?
        let episodes: [DemoEpisode]?
        let cast: [String]?
        let resume: Resume?
    }

    static func parse(_ data: Data) throws -> Catalog {
        let file = try JSONDecoder().decode(File.self, from: data)
        let titles = try file.titles.map { entry in
            var title = Title(id: entry.id, name: entry.title, year: entry.year, rating: entry.rating, kind: entry.kind,
                  isMovie: entry.kind == .movie, state: try state(entry.state, percent: entry.percent),
                  posterURL: DemoArt.url(entry.motif, hue: entry.hue, title: entry.title),
                  backdropURL: DemoArt.url(entry.motif, hue: entry.hue, title: nil),
                  overview: entry.overview, languages: entry.languages, resume: entry.resume, watchlisted: false)
            title.subtitleLanguages = entry.subtitles
            if !title.isMovie && title.state == .available {
                title.episodes = EpisodeCount(here: entry.here ?? entry.total ?? 1, total: entry.total ?? 1)
            }
            return title
        }
        let known = Set(titles.map(\.id))
        let used = [file.hero] + file.continueWatching + file.requested + file.topTen + file.recentlyAdded + file.related
        if let unknown = used.first(where: { !known.contains($0) }) { throw CatalogError.unknownTitle(unknown) }
        let extras = Dictionary(uniqueKeysWithValues: file.titles.map { entry in
            let episodes = (entry.episodes ?? []).map {
                Episode(id: "\($0.season)-\($0.number)", season: $0.season, number: Decimal($0.number), name: $0.name,
                        minutes: $0.minutes, progress: $0.progress > 0 ? $0.progress : nil, isCompleted: $0.progress >= 1)
            }
            return (entry.id, Extra(runtimeMinutes: entry.runtimeMinutes, seasonCount: entry.seasons, episodes: episodes,
                                    cast: entry.cast ?? []))
        })
        return Catalog(hero: file.hero, continueWatching: file.continueWatching, requested: file.requested, topTen: file.topTen,
                       recentlyAdded: file.recentlyAdded, related: file.related, titles: titles, extras: extras)
    }

    private static func state(_ name: String, percent: Int?) throws -> TitleState {
        switch name {
        case "available": .available
        case "missing": .missing
        case "searching": .searching
        case "downloading": .downloading(percent: percent.map { min(100, max(0, $0)) })
        case "notGerman": .notInLanguage(language: "de", offered: ["en", "ja"])
        case "nowhere": .nowhere
        default: throw CatalogError.unknownState(name)
        }
    }
}
