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
    /// The flag of the language's country, else its code in capitals.
    static func text(_ languages: [String]) -> String {
        languages.compactMap { value in
            guard let country = Language.country(value) else {
                let code = Language.code(value)
                return code.isEmpty ? nil : code.uppercased()
            }
            // Two "regional indicator" letters make the flag.
            return String(String.UnicodeScalarView(country.uppercased().unicodeScalars.compactMap {
                Unicode.Scalar($0.value - 65 + 0x1F1E6)
            }))
        }.joined(separator: " ")
    }

    /// The flag before the language's name; a name that is only the code stands alone.
    static func named(_ language: String, _ name: String) -> String {
        let mark = text([language])
        return mark.isEmpty || mark == name ? name : "\(mark) \(name)"
    }

    /// Only the viewer's own languages: a flag alone is sound, with "CC" subtitles only.
    static func line(audio: [String], subtitles: [String], viewer: [String]) -> String {
        var marks: [String] = []
        for code in viewer.prefix(2) {
            // The file's own region decides the flag.
            if let found = audio.first(where: { Language.code($0) == code }) {
                marks.append(text([found]))
            } else if let found = subtitles.first(where: { Language.code($0) == code }) {
                marks.append("\(text([found])) CC")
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

    /// "2024 · Film"; an unknown year is left out.
    var yearAndKind: String {
        let word = switch kind {
        case .movie: Texts.oneMovie
        case .series: Texts.oneSeries
        case .anime: Texts.anime
        }
        return [year.map(String.init), word].compactMap { $0 }.joined(separator: " · ")
    }

    /// What is under way with the title. That it is there or missing is said by the cover's marks, not in words.
    var progressText: String? {
        switch state {
        case .available, .missing: nil
        default: shortStateText
        }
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
