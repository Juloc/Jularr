struct RequestLocale: Sendable, Equatable {
    let id: Int64
    let code: String

    /// The one that matches the viewer's audio language, else the first.
    static func pick(_ locales: [RequestLocale], wanted: String?) -> RequestLocale? {
        locales.first { wanted != nil && Language.code($0.code) == Language.code(wanted!) } ?? locales.first
    }
}
