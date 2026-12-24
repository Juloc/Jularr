/// The answer of a search: what can be watched first, then the rest.
struct SearchResults: Equatable, Sendable {
    /// How far the catalogs outside the library are.
    enum Online: Equatable, Sendable { case asking, answered, silent }

    var here: [Title] = []
    var missing: [Title] = []
    var online = Online.answered
    /// The pages that come next; nil when everything is shown.
    var next: SearchPages?

    var isEmpty: Bool { here.isEmpty && missing.isEmpty }
    var all: [Title] { here + missing }

    mutating func update(_ id: String, _ change: (inout Title) -> Void) {
        for index in here.indices where here[index].id == id { change(&here[index]) }
        for index in missing.indices where missing[index].id == id { change(&missing[index]) }
    }

    /// Puts further pages behind what is shown. A shown title keeps its place and none is there twice. The catalogs
    /// outside are at their end when their page brought nothing new.
    mutating func append(_ more: MoreResults) {
        var known = Set(all.map(\.id))
        for title in more.library where known.insert(title.id).inserted { here.append(title) }
        var brought = false
        for title in more.online ?? [] where known.insert(title.id).inserted {
            brought = true
            if title.state == .available { here.append(title) } else { missing.append(title) }
        }
        var pages = more.next
        if more.online != nil && !brought { pages.online = nil }
        next = pages.orNil
    }
}

/// The page to ask next of the own library and of the catalogs outside; nil where there is none.
struct SearchPages: Equatable, Sendable {
    var library: Int?
    var online: Int?

    var orNil: SearchPages? { library == nil && online == nil ? nil : self }
}

/// What one further round of pages brought.
struct MoreResults: Equatable, Sendable {
    var library: [Title] = []
    /// Nil when the catalogs outside were not asked or did not answer.
    var online: [Title]?
    /// What to ask after this; a part that did not answer keeps its page.
    var next: SearchPages
}

enum SearchOrder {
    /// The library's hits lead; the other catalogs take turns; a title both know is shown once.
    static func join(library: [Title], outside: [[Title]], online: SearchResults.Online = .answered) -> SearchResults {
        let own = StartRows.distinct(library)
        let known = Set(own.map(\.id))
        let rest = StartRows.distinct(StartRows.interleave(outside)).filter { !known.contains($0.id) }
        return SearchResults(here: own + rest.filter { $0.state == .available }, missing: rest.filter { $0.state != .available },
                             online: online)
    }
}
