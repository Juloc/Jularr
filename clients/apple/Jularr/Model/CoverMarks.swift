/// Where a cover stands; that decides which marks it carries.
enum CoverPlace: Sendable {
    case search, favorites, favoriteRequests, topTen, discover, related, person
    /// The library and "recently added": what is there anyway, so only what is partly there is said.
    case library
    case continueWatching, requested

    /// A title can be missing here.
    var canMiss: Bool {
        switch self {
        case .search, .favorites, .topTen, .discover, .related, .person: true
        case .favoriteRequests, .library, .continueWatching, .requested: false
        }
    }
}

enum CoverTag: Equatable, Sendable {
    case available
    case episodes(here: Int, total: Int)
}

/// The small tag and the heart of one cover.
struct CoverMarks: Equatable, Sendable {
    var tag: CoverTag?
    var heart: Bool

    static func marks(for title: Title, at place: CoverPlace) -> CoverMarks {
        // Everything on the favorites page is a favorite.
        let heart = place != .favorites && place != .favoriteRequests
        return CoverMarks(tag: shownTag(for: title, at: place), heart: heart)
    }

    private static func shownTag(for title: Title, at place: CoverPlace) -> CoverTag? {
        guard title.state == .available else { return nil }
        switch place {
        case .favoriteRequests, .continueWatching, .requested: return nil
        default: break
        }
        if !title.isMovie, let count = title.episodes, count.isPartial {
            return .episodes(here: count.here, total: count.total)
        }
        // A series without numbers may be partly there, so nothing is claimed.
        let complete = title.isMovie || title.episodes?.isComplete == true
        return place.canMiss && complete ? .available : nil
    }
}
