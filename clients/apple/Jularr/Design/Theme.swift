import SwiftUI

/// The one place for the accent and the corners; colours, type and materials are otherwise the system's.
enum Theme {
    /// Neutral: white in dark, black in light. It has to be UIKit's dynamic label colour: as the root tint,
    /// `Color.primary` reaches alerts already resolved and was black on dark glass.
    static let accent = Color(uiColor: .label)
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
    var factsLine: String {
        var parts = ["★ \(rating.formatted(.number.precision(.fractionLength(1)).locale(Locale(identifier: "de_DE"))))", String(year)]
        if let seasons { parts.append("\(seasons) \(seasons == 1 ? Texts.season : Texts.seasons)") }
        if let runtimeMinutes { parts.append("\(runtimeMinutes) \(Texts.minutes)") }
        let flags = Flags.text(languages)
        if !flags.isEmpty { parts.append(flags) }
        return parts.joined(separator: "  ")
    }

    var stateText: String? {
        switch state {
        case .available: nil
        case .missing: Texts.missing
        case .searching: Texts.searching
        case .downloading(let percent): Texts.loadingPercent(percent)
        case .notGerman: Texts.notGerman
        case .nowhere: Texts.nowhere
        }
    }
}
