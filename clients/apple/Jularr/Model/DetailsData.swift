import Foundation

/// The work as the server describes it.
struct WorkHead: Sendable, Equatable {
    var title: Title
    var runtimeMinutes: Int?
    /// What the work record says; the files decide once they are known.
    var seemsAvailable: Bool
    var isRequestable: Bool
    /// The work has a running request.
    var isRequested: Bool
}

/// One playable file of a film.
struct Edition: Sendable, Equatable {
    var audio: [String]
    var subtitles: [String]
}

/// Where the viewer stopped in this title, from Continue Watching.
struct WorkResume: Sendable, Equatable {
    var assetID: Int64?
    var resume: Resume
}

/// One piece of the details page as it arrives. Only the head is essential.
enum DetailsPart: Sendable {
    case head(WorkHead)
    case seasons([Season])
    case editions([Edition])
    case cast([CastMember])
    case related([Title])
    case request(RequestState?)
    case resume(WorkResume?)
    case headFailed(APIError)
    case unauthorized
}

/// What only the details page knows. A part that has not arrived is nil or empty.
struct DetailsData: Sendable, Equatable {
    var head: WorkHead?
    var failure: APIError?
    var seasons: [Season]?
    var editions: [Edition]?
    var cast: [CastMember] = []
    var related: [Title] = []
    var request: RequestState?
    var resume: WorkResume?

    mutating func apply(_ part: DetailsPart) {
        switch part {
        case .head(let value): head = value; failure = nil
        case .seasons(let value): seasons = value
        case .editions(let value): editions = value
        case .cast(let value): cast = value
        case .related(let value): related = value
        case .request(let value): request = value
        case .resume(let value): resume = value
        case .headFailed(let error): if head == nil { failure = error }
        case .unauthorized: break
        }
    }

    /// Nil while the files are not known.
    var hasFiles: Bool? {
        guard let head else { return nil }
        if head.title.isMovie { return editions.map { !$0.isEmpty } }
        return seasons.map { $0.contains { $0.episodes.contains(where: \.isPlayable) } }
    }

    /// The TV app's order: files, then the own request, then what the work record guesses.
    var state: TitleState? {
        guard let head else { return nil }
        if hasFiles == true { return .available }
        if let request, request.kind != .done, let state = request.titleState { return state }
        if hasFiles == nil && head.seemsAvailable { return .available }
        if head.isRequested && request == nil { return .requested }
        return .missing
    }

    /// The card with everything the page knows better.
    func merged(into card: Title?) -> Title? {
        guard let head, let state else { return card }
        var title = head.title
        title.state = state
        title.requestID = request?.id ?? card?.requestID
        title.resume = resume?.resume
        if title.episodes == nil { title.episodes = card?.episodes }
        if title.posterURL == nil { title.posterURL = card?.posterURL }
        if title.backdropURL == nil { title.backdropURL = card?.backdropURL ?? title.posterURL }
        let audio = (editions ?? []).flatMap(\.audio).map(Language.code)
        title.languages = audio.isEmpty ? card?.languages ?? head.title.languages : audio.reduce(into: [String]()) { if !$0.contains($1) { $0.append($1) } }
        let subtitles = (editions ?? []).flatMap(\.subtitles).map(Language.code)
        title.subtitleLanguages = subtitles.isEmpty ? card?.subtitleLanguages : StartRows.distinctCodes(subtitles)
        return title
    }

    var seasonCount: Int? {
        guard let count = seasons?.filter({ $0.number > 0 }).count, count > 0 else { return nil }
        return count
    }

    /// Regular seasons in order, specials last: the order "next episode" is counted in.
    var orderedEpisodes: [Episode] {
        (seasons ?? []).sorted { ($0.number == 0 ? 1 : 0, $0.number) < ($1.number == 0 ? 1 : 0, $1.number) }
            .flatMap { $0.episodes.sorted { $0.number < $1.number } }
    }

    /// The one in Continue Watching, else the first one not watched, else the first one there is.
    var nextEpisode: Episode? {
        let there = orderedEpisodes.filter(\.isPlayable)
        if let asset = resume?.assetID, let found = there.first(where: { $0.assetID == asset }) { return found }
        return there.first { !$0.isCompleted } ?? there.first
    }

    /// The viewer's pick, else the next episode's season, else the first regular one.
    func shownSeason(chosen: Int?) -> Int? {
        let numbers = (seasons ?? []).map(\.number)
        if let chosen, numbers.contains(chosen) { return chosen }
        if let next = nextEpisode?.season, numbers.contains(next) { return next }
        return numbers.first { $0 > 0 } ?? numbers.first
    }
}
