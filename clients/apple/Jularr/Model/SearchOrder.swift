/// The answer of a search: what can be watched first, then the rest.
struct SearchResults: Equatable, Sendable {
    var here: [Title] = []
    var missing: [Title] = []
    /// The online catalogs did not answer.
    var onlyOwn = false

    var isEmpty: Bool { here.isEmpty && missing.isEmpty }
    var all: [Title] { here + missing }

    mutating func update(_ id: String, _ change: (inout Title) -> Void) {
        for index in here.indices where here[index].id == id { change(&here[index]) }
        for index in missing.indices where missing[index].id == id { change(&missing[index]) }
    }
}

enum SearchOrder {
    /// The library's hits lead; the other catalogs take turns; a title both know is shown once.
    static func join(library: [Title], outside: [[Title]], onlyOwn: Bool = false) -> SearchResults {
        let own = StartRows.distinct(library)
        let known = Set(own.map(\.id))
        let rest = StartRows.distinct(StartRows.interleave(outside)).filter { !known.contains($0.id) }
        return SearchResults(here: own + rest.filter { $0.state == .available }, missing: rest.filter { $0.state != .available },
                             onlyOwn: onlyOwn)
    }
}
