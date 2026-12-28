import Foundation

/// A colour in the sRGB space, each part from 0 to 1.
struct RGB: Sendable, Equatable {
    var red: Double
    var green: Double
    var blue: Double

    static let white = RGB(red: 1, green: 1, blue: 1)

    init(red: Double, green: Double, blue: Double) {
        (self.red, self.green, self.blue) = (red, green, blue)
    }

    init(hex: UInt32) {
        self.init(red: Double(hex >> 16 & 0xFF) / 255, green: Double(hex >> 8 & 0xFF) / 255, blue: Double(hex & 0xFF) / 255)
    }

    private var luminance: Double {
        func linear(_ part: Double) -> Double {
            part <= 0.04045 ? part / 12.92 : pow((part + 0.055) / 1.055, 2.4)
        }
        return 0.2126 * linear(red) + 0.7152 * linear(green) + 0.0722 * linear(blue)
    }

    /// The contrast ratio of the accessibility rules, 1 to 21.
    func contrast(with other: RGB) -> Double {
        (max(luminance, other.luminance) + 0.05) / (min(luminance, other.luminance) + 0.05)
    }

    /// The same colour, as much darker as it takes to be read on `background`, which is a light one.
    func darkened(toContrast wanted: Double, on background: RGB) -> RGB {
        var colour = self
        while colour.contrast(with: background) < wanted && colour.luminance > 0 {
            colour = RGB(red: colour.red * 0.95, green: colour.green * 0.95, blue: colour.blue * 0.95)
        }
        return colour
    }
}

/// The colour of the small things: symbols, progress and the selected tab. Kept on the device.
enum AccentChoice: String, CaseIterable, Sendable {
    case neutral, blue, violet, teal, pink, gold

    static let key = "look.accent"

    /// What was stored; neutral for nothing and for a colour this app no longer has.
    init(stored: String?) {
        self = stored.flatMap(AccentChoice.init(rawValue:)) ?? .neutral
    }

    /// The colour in the dark; nil for neutral, which is the system's black and white.
    var colour: RGB? {
        switch self {
        case .neutral: nil
        case .blue: RGB(hex: 0x4C8DFF)
        case .violet: RGB(hex: 0x8B7BFF)
        case .teal: RGB(hex: 0x22C3B4)
        case .pink: RGB(hex: 0xFF6B9A)
        case .gold: RGB(hex: 0xFFC24B)
        }
    }

    /// The colour on a white page, dark enough for text.
    var colourOnLight: RGB? { colour?.darkened(toContrast: 4.5, on: .white) }
}

/// Light, dark or as the system says. Kept on the device.
enum AppearanceChoice: String, CaseIterable, Sendable {
    case automatic, light, dark

    static let key = "look.appearance"

    init(stored: String?) {
        self = stored.flatMap(AppearanceChoice.init(rawValue:)) ?? .automatic
    }
}

/// The server's roles of a person, in its numbering.
enum PersonRole: Int, Sendable {
    case actor = 1, guest, director, writer, composer, creator, author, illustrator, artist, developer, narrator, translator
}

/// What stands under a person's name: the role and, where the server names one, the part played.
struct PersonRoles: Sendable, Equatable {
    var role: PersonRole?
    var credit: String?

    static func line(roleID: Int?, credit: String?) -> PersonRoles {
        let text = credit?.trimmingCharacters(in: .whitespacesAndNewlines)
        return PersonRoles(role: roleID.flatMap(PersonRole.init(rawValue:)), credit: text.flatMap { $0.isEmpty ? nil : $0 })
    }
}

/// One sign-in of the account.
struct DeviceSession: Sendable, Equatable, Identifiable {
    let id: String
    var createdAt: Date
    var isCurrent: Bool
    /// Only a paired device has a name and a platform; a browser has neither.
    var deviceName: String?
    var platform: String?
}

extension [DeviceSession] {
    /// This device apart from the others, the newest first.
    var others: [DeviceSession] { filter { !$0.isCurrent }.sorted { $0.createdAt > $1.createdAt } }
}

/// What the account watched in a number of days.
struct ViewingStatistics: Sendable, Equatable {
    struct Finished: Sendable, Equatable {
        var mediaTypeID: Int
        var count: Int
    }

    struct Watched: Sendable, Equatable, Identifiable {
        let id: Int64
        var title: String
        var durationMs: Int64
    }

    var watchedMs: Int64 = 0
    var completed: [Finished] = []
    var top: [Watched] = []

    /// The server's media types 1 and 2; books, music and games are not this app's.
    var films: Int { finished(1) }
    var episodes: Int { finished(2) }

    var isEmpty: Bool { watchedMs <= 0 && films == 0 && episodes == 0 && top.isEmpty }

    private func finished(_ type: Int) -> Int {
        completed.filter { $0.mediaTypeID == type }.reduce(0) { $0 + $1.count }
    }
}

/// A duration in whole hours and the minutes left over.
struct WatchTime: Sendable, Equatable {
    var hours: Int
    var minutes: Int

    init(milliseconds: Int64) {
        let all = Int(max(0, milliseconds) / 60_000)
        (hours, minutes) = (all / 60, all % 60)
    }
}

/// The days the statistics can look back.
enum StatisticsRange: Int, CaseIterable, Sendable {
    case week = 7, month = 30, year = 365
}
