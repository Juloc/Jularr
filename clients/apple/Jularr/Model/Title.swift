import Foundation

enum TitleKind: String, Codable, Sendable { case movie, series, anime }

/// Where a title stands. Only a download knows a percentage, and only when the server says one.
enum TitleState: Equatable, Hashable, Codable, Sendable {
    case available
    case missing
    /// Asked for, waiting for somebody to approve it.
    case requested
    case searching
    case downloading(percent: Int?)
    /// Nothing found in the searched language; `offered` are the languages it is there in.
    case notInLanguage(language: String, offered: [String])
    case nowhere

    /// Still moving on the server, so it is worth asking again.
    var isInProgress: Bool {
        switch self {
        case .searching, .downloading: true
        default: false
        }
    }
}

/// Where the viewer stopped. What the server does not say is absent.
struct Resume: Codable, Sendable, Hashable {
    /// Season and episode; empty for a film.
    var label: String
    var secondsLeft: Int?
    var progress: Double?
}

/// How many of a series' episodes are there. A total of zero: only some are there, and no number was said.
struct EpisodeCount: Codable, Sendable, Hashable {
    var here: Int
    var total: Int
    var isComplete: Bool { total > 0 && here >= total }
    var isPartial: Bool { total > 0 && here < total }
}

/// What a card can come without. Nil is unknown.
struct WorkPresence: Sendable, Equatable {
    var episodes: EpisodeCount?
    var watchlisted: Bool?
}

/// What a card knows. Everything else belongs to the details page.
struct Title: Codable, Sendable, Identifiable, Hashable {
    /// The server's work id as text.
    let id: String
    var name: String
    var year: Int?
    var rating: Double?
    var kind: TitleKind
    var isMovie: Bool
    var state: TitleState
    var posterURL: URL?
    var backdropURL: URL?
    /// Where a wide picture may be; the server did not say, so it can be missing.
    var guessedBackdropURL: URL?
    var overview: String?
    /// Audio languages, two letters each.
    var languages: [String] = []
    var resume: Resume?
    /// Nil while the server has not said.
    var watchlisted: Bool?
    var requestID: Int64?
    /// Only series have it, and only where the server counted.
    var episodes: EpisodeCount?
    /// Subtitle languages, two letters each.
    var subtitleLanguages: [String]?
}

struct Episode: Sendable, Hashable, Identifiable {
    let id: String
    let season: Int
    let number: Decimal
    var name: String?
    var minutes: Int?
    var imageURL: URL?
    var progress: Double?
    var isCompleted = false
    var isPlayable = true
    /// The file that plays it.
    var assetID: Int64?
}

struct Season: Sendable, Hashable, Identifiable {
    let number: Int
    var episodes: [Episode]
    var id: Int { number }
}

struct CastMember: Sendable, Hashable, Identifiable {
    let id: String
    let name: String
    /// The part played or the job, as the server names it.
    var role: String?
    /// The server's role number.
    var roleID: Int?
    var imageURL: URL?
}
