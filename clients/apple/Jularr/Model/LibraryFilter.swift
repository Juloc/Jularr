import Foundation

/// The orders the server's library offers, with its LibrarySortType ids.
enum LibrarySort: Int, CaseIterable, Sendable { case added = 1, title, year }

/// Watched or not, as the TV app offers it; a title only started is in neither of the two.
enum SeenFilter: CaseIterable, Sendable {
    case all, unwatched, watched

    /// The server's ProgressStateType id.
    var progressStateID: Int? {
        switch self {
        case .all: nil
        case .unwatched: 1
        case .watched: 3
        }
    }
}

/// One audio language, with every spelling the server has for it.
struct LanguageChoice: Equatable, Hashable, Sendable {
    let code: String
    let raw: [String]

    static func group(_ raw: [String]) -> [LanguageChoice] {
        var order: [String] = []
        var spellings: [String: [String]] = [:]
        for value in raw {
            let code = Language.code(value)
            if code.isEmpty { continue }
            if spellings[code] == nil { order.append(code) }
            spellings[code, default: []].append(value)
        }
        return order.map { LanguageChoice(code: $0, raw: spellings[$0] ?? []) }
    }
}

struct LibraryFilter: Equatable, Sendable {
    /// Nil means films, series and anime together.
    var kind: TitleKind?
    var genre: String?
    var language: LanguageChoice?
    var sort = LibrarySort.added
    var seen = SeenFilter.all

    /// Something narrows the list; the order does not.
    var isNarrowing: Bool { kind != nil || genre != nil || language != nil || seen != .all }

    /// Another type has other genres, so the genre goes.
    func with(kind: TitleKind?) -> LibraryFilter {
        var next = self
        next.kind = kind
        if kind != self.kind { next.genre = nil }
        return next
    }

    /// The same order with nothing narrowing it.
    var cleared: LibraryFilter { LibraryFilter(sort: sort) }
}

/// What the library can be narrowed by.
struct FilterOptions: Equatable, Sendable {
    var genres: [String] = []
    var languages: [LanguageChoice] = []
}
