import Foundation

enum TitleKind: String, Codable, Sendable { case movie, series, anime }

/// Where a title stands. Only a download knows a percentage, and it comes from the server.
enum TitleState: Equatable, Sendable {
    case available
    case missing
    case searching
    case downloading(percent: Int)
    case notGerman
    case nowhere
}

struct Episode: Codable, Sendable, Hashable, Identifiable {
    let season: Int
    let number: Int
    let name: String
    let minutes: Int
    let progress: Double
    var id: String { "\(season)-\(number)" }
}

struct Resume: Codable, Sendable, Hashable {
    let label: String
    let secondsLeft: Int
    let progress: Double
}

struct Title: Sendable, Identifiable, Hashable {
    let id: String
    let name: String
    let year: Int
    let rating: Double
    let kind: TitleKind
    var state: TitleState
    let posterPath: String
    let backdropPath: String
    let languages: [String]
    let overview: String
    let runtimeMinutes: Int?
    let seasons: Int?
    let episodes: [Episode]
    let cast: [String]
    let resume: Resume?

    var posterURL: URL? { URL(string: "https://image.tmdb.org/t/p/w500\(posterPath)") }
    var backdropURL: URL? { URL(string: "https://image.tmdb.org/t/p/w1280\(backdropPath)") }

    static func == (lhs: Title, rhs: Title) -> Bool { lhs.id == rhs.id && lhs.state == rhs.state }
    func hash(into hasher: inout Hasher) { hasher.combine(id) }
}
