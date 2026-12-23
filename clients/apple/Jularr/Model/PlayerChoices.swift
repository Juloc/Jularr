import Foundation

/// The server's picture qualities.
enum PictureQuality: Int, CaseIterable, Sendable {
    case automatic = 1, original, high, saver

    /// Automatic is left to the server's setting for this device.
    var requested: Int? { self == .automatic ? nil : rawValue }
}

enum VideoFormat: String, CaseIterable, Sendable {
    case fit, zoom, stretch

    var doubleTapped: VideoFormat { self == .fit ? .zoom : .fit }

    /// Fingers apart fill the screen, together show the whole picture.
    func pinched(_ scale: Double) -> VideoFormat {
        if scale > 1.05 { return .zoom }
        return scale < 0.95 ? .fit : self
    }

    private static let key = "player.format"

    static func stored(in defaults: UserDefaults) -> VideoFormat {
        defaults.string(forKey: key).flatMap(VideoFormat.init(rawValue:)) ?? .fit
    }

    func store(in defaults: UserDefaults) { defaults.set(rawValue, forKey: VideoFormat.key) }
}

/// How subtitle lines look on this device.
struct SubtitleStyle: Sendable, Equatable {
    enum Size: String, CaseIterable, Sendable { case small, medium, large }
    enum Colour: String, CaseIterable, Sendable { case white, yellow }

    var size = Size.medium
    var colour = Colour.white
    var background = true

    static func stored(in defaults: UserDefaults) -> SubtitleStyle {
        var style = SubtitleStyle()
        if let size = defaults.string(forKey: "player.subtitle.size").flatMap(Size.init(rawValue:)) { style.size = size }
        if let colour = defaults.string(forKey: "player.subtitle.colour").flatMap(Colour.init(rawValue:)) { style.colour = colour }
        if defaults.object(forKey: "player.subtitle.background") != nil {
            style.background = defaults.bool(forKey: "player.subtitle.background")
        }
        return style
    }

    func store(in defaults: UserDefaults) {
        defaults.set(size.rawValue, forKey: "player.subtitle.size")
        defaults.set(colour.rawValue, forKey: "player.subtitle.colour")
        defaults.set(background, forKey: "player.subtitle.background")
    }
}

enum PlayerSpeeds {
    /// The TV app's speeds, with the one in use when it is another.
    static func offered(current: Double) -> [Double] {
        let usual = [0.75, 1.0, 1.25, 1.5, 2.0]
        return usual.contains(current) ? usual : (usual + [current]).sorted()
    }
}
