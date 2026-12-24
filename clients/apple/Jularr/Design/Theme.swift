import SwiftUI
import UIKit

/// The one place for the accent and the corners; colours, type and materials are otherwise the system's.
enum Theme {
    /// The same black and white whatever accent the viewer chose: the one filled button of a page stays neutral.
    static let neutral = Color(uiColor: .label)
    /// Text and symbols on the one button filled with the accent.
    static let onAccent = Color(.systemBackground)
    /// Posters and wide cards, episode pictures, small pictures in rows.
    static let cardShape = RoundedRectangle(cornerRadius: 18, style: .continuous)
    static let episodeShape = RoundedRectangle(cornerRadius: 16, style: .continuous)
    static let rowShape = RoundedRectangle(cornerRadius: 12, style: .continuous)
    /// The tags on covers, the same in light and dark.
    static let availableFill = Color(red: 0.290, green: 0.871, blue: 0.502)
    static let availableInk = Color(red: 0.020, green: 0.180, blue: 0.086)
    static let partialFill = Color(red: 0.984, green: 0.749, blue: 0.361)
    static let partialInk = Color(red: 0.231, green: 0.114, blue: 0.016)
}

enum Flags {
    static func text(_ languages: [String]) -> String {
        languages.map { code in
            switch code {
            case "de": "🇩🇪"
            case "en": "🇺🇸"
            case "ja": "🇯🇵"
            case "es": "🇪🇸"
            case "fr": "🇫🇷"
            case "it": "🇮🇹"
            case "ko": "🇰🇷"
            default: ""
            }
        }.joined(separator: " ")
    }

    /// Only the viewer's own languages: a flag alone is sound, with "CC" subtitles only.
    static func line(audio: [String], subtitles: [String], viewer: [String]) -> String {
        var marks: [String] = []
        for code in viewer.prefix(2) {
            let flag = text([code])
            if flag.isEmpty { continue }
            if audio.contains(code) {
                marks.append(flag)
            } else if subtitles.contains(code) {
                marks.append("\(flag) CC")
            }
        }
        return marks.joined(separator: " ")
    }
}

extension Title {
    /// Only what is known; the page adds seasons and runtime.
    func factsLine(seasons: Int? = nil, runtimeMinutes: Int? = nil, viewer: [String]) -> String {
        var parts: [String] = []
        if let rating { parts.append("★ \(rating.formatted(.number.precision(.fractionLength(1)).locale(Texts.locale)))") }
        if let year { parts.append(String(year)) }
        if let seasons { parts.append(Texts.seasons(seasons)) }
        if let runtimeMinutes { parts.append(Texts.minutes(runtimeMinutes)) }
        let flags = Flags.line(audio: languages, subtitles: subtitleLanguages ?? [], viewer: viewer)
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

    /// Beside the ring the percent says it all, without the word "loading".
    var shortStateText: String? {
        if case .downloading(let percent?) = state { return "\(percent) %" }
        return stateText
    }
}

extension AccentChoice {
    /// Nil leaves the system's black and white.
    var tint: Color? {
        guard let dark = colour, let light = colourOnLight else { return nil }
        return Color(uiColor: UIColor { traits in
            let part = traits.userInterfaceStyle == .dark ? dark : light
            return UIColor(red: part.red, green: part.green, blue: part.blue, alpha: 1)
        })
    }
}
