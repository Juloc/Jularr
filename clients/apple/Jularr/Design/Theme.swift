import SwiftUI

/// The one place for the accent; colours, type and materials are otherwise the system's.
enum Theme {
    static let accent = Color(red: 0x4C / 255, green: 0x8D / 255, blue: 0xFF / 255)
    static let cardShape = RoundedRectangle(cornerRadius: 12, style: .continuous)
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
