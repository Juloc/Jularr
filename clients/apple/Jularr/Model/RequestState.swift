/// What the server says about the viewer's request for a title (request states 1 to 6).
struct RequestState: Sendable, Equatable {
    enum Kind: Int, Sendable { case approval = 1, searching, downloading, done, notFound, rejected }

    /// Nil while a new request has no number yet.
    var id: Int64?
    var kind: Kind
    var percent: Int?
    /// The language searched, two letters.
    var language = ""
    /// Other languages the title is there in, when nothing was found.
    var found: [String] = []

    /// The languages offered instead: none that was searched, at most two.
    var offered: [String] {
        guard kind == .notFound else { return [] }
        let searched = Language.code(language)
        var result: [String] = []
        for code in found.map(Language.code) where !code.isEmpty && code != searched && !result.contains(code) {
            result.append(code)
        }
        return Array(result.prefix(2))
    }

    /// How a title without files looks because of this request; nil when the request says nothing.
    var titleState: TitleState? {
        switch kind {
        case .approval: .requested
        case .searching: .searching
        case .downloading: .downloading(percent: percent.map { min(100, max(0, $0)) })
        case .done: .available
        case .notFound: offered.isEmpty ? .nowhere : .notInLanguage(language: Language.code(language), offered: offered)
        case .rejected: nil
        }
    }
}

/// Language codes the way the website reads them: three-letter and regional codes become the two letters of the language.
enum Language {
    private static let threeLetter = [
        "jpn": "ja", "eng": "en", "ger": "de", "deu": "de", "fre": "fr", "fra": "fr", "spa": "es", "ita": "it",
        "dut": "nl", "nld": "nl", "pol": "pl", "por": "pt", "rus": "ru", "kor": "ko", "chi": "zh", "zho": "zh"
    ]

    static func code(_ value: String) -> String {
        let code = value.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        if let short = threeLetter[code] { return short }
        let parts = code.split(whereSeparator: { $0 == "-" || $0 == "_" })
        return parts.first.map(String.init) ?? code
    }
}
