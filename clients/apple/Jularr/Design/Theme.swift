import SwiftUI

/// The one place for the accent and the corners; colours, type and materials are otherwise the system's.
enum Theme {
    /// Neutral: black in light, white in dark. It is the app's AccentColor asset, so the system itself tints bars,
    /// buttons and alerts; no `.tint` at the root, which reached alerts already resolved.
    static let accent = Color.accentColor
    /// Text and symbols on the one button filled with the accent.
    static let onAccent = Color(.systemBackground)
    /// Posters and wide cards, episode pictures, small pictures in rows.
    static let cardShape = RoundedRectangle(cornerRadius: 18, style: .continuous)
    static let episodeShape = RoundedRectangle(cornerRadius: 16, style: .continuous)
    static let rowShape = RoundedRectangle(cornerRadius: 12, style: .continuous)
}

enum Flags {
    static func text(_ languages: [String]) -> String {
        languages.map { code in
            switch code {
            case "de": "🇩🇪"
            case "en": "🇺🇸"
            case "ja": "🇯🇵"
            default: ""
            }
        }.joined(separator: " ")
    }
}

extension Title {
    /// Only what is known; the page adds seasons and runtime.
    func factsLine(seasons: Int? = nil, runtimeMinutes: Int? = nil) -> String {
        var parts: [String] = []
        if let rating { parts.append("★ \(rating.formatted(.number.precision(.fractionLength(1)).locale(Texts.locale)))") }
        if let year { parts.append(String(year)) }
        if let seasons { parts.append(Texts.seasons(seasons)) }
        if let runtimeMinutes { parts.append(Texts.minutes(runtimeMinutes)) }
        let flags = Flags.text(languages)
        if !flags.isEmpty { parts.append(flags) }
        return parts.joined(separator: "  ")
    }

    var stateText: String? {
        switch state {
        case .available: nil
        case .missing: Texts.missing
        case .requested: Texts.awaiting
        case .searching: Texts.searching
        case .downloading(let percent): Texts.loadingPercent(percent)
        case .notInLanguage(let language, _): Texts.notIn(language)
        case .nowhere: Texts.nowhere
        }
    }
}
