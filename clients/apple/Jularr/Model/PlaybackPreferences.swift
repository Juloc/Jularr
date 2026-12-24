/// The profile's playback choices, whole as the server keeps them, so saving one sends the others back unchanged.
struct PlaybackPreferences: Sendable, Equatable {
    var audioLanguage: String?
    var subtitleLanguage: String?
    var subtitleModeTypeId = 4
    var speed = 1.0
    var autoplayNext = false
    var introSkipModeTypeId = SkipMode.button.rawValue
    var outroSkipModeTypeId = SkipMode.button.rawValue
    var autoplayPreviews = true
    var keepScreenOn = true
    var secondSubtitleLanguage: String?

    var introSkip: SkipMode {
        get { SkipMode(rawValue: introSkipModeTypeId) ?? .button }
        set { introSkipModeTypeId = newValue.rawValue }
    }

    var outroSkip: SkipMode {
        get { SkipMode(rawValue: outroSkipModeTypeId) ?? .button }
        set { outroSkipModeTypeId = newValue.rawValue }
    }
}

extension PlaybackPreferences {
    /// The viewer's own languages for the flags of a title, at most two: the sound, then the subtitles, which follow
    /// the app where nothing is chosen.
    func viewerLanguages(app: String) -> [String] {
        let chosen = [audioLanguage, subtitleLanguage ?? app, secondSubtitleLanguage].compactMap { $0 }
        return Array(StartRows.distinctCodes(chosen.map(Language.code).filter { !$0.isEmpty }).prefix(2))
    }
}

extension PlaybackPreferences: Codable {
    private enum Key: String, CodingKey {
        case audioLanguage, subtitleLanguage, subtitleModeTypeId, speed, autoplayNext, introSkipModeTypeId,
             outroSkipModeTypeId, autoplayPreviews, keepScreenOn, secondSubtitleLanguage
    }

    init(from decoder: any Decoder) throws {
        let values = try decoder.container(keyedBy: Key.self)
        audioLanguage = try values.decodeIfPresent(String.self, forKey: .audioLanguage)
        subtitleLanguage = try values.decodeIfPresent(String.self, forKey: .subtitleLanguage)
        subtitleModeTypeId = try values.decodeIfPresent(Int.self, forKey: .subtitleModeTypeId) ?? 4
        speed = try values.decode(Double.self, forKey: .speed)
        autoplayNext = try values.decode(Bool.self, forKey: .autoplayNext)
        introSkipModeTypeId = try values.decode(Int.self, forKey: .introSkipModeTypeId)
        outroSkipModeTypeId = try values.decode(Int.self, forKey: .outroSkipModeTypeId)
        autoplayPreviews = try values.decodeIfPresent(Bool.self, forKey: .autoplayPreviews) ?? true
        keepScreenOn = try values.decodeIfPresent(Bool.self, forKey: .keepScreenOn) ?? true
        secondSubtitleLanguage = try values.decodeIfPresent(String.self, forKey: .secondSubtitleLanguage)
    }

    /// An unset language is written as null, not left out.
    func encode(to encoder: any Encoder) throws {
        var values = encoder.container(keyedBy: Key.self)
        try values.encode(audioLanguage, forKey: .audioLanguage)
        try values.encode(subtitleLanguage, forKey: .subtitleLanguage)
        try values.encode(subtitleModeTypeId, forKey: .subtitleModeTypeId)
        try values.encode(speed, forKey: .speed)
        try values.encode(autoplayNext, forKey: .autoplayNext)
        try values.encode(introSkipModeTypeId, forKey: .introSkipModeTypeId)
        try values.encode(outroSkipModeTypeId, forKey: .outroSkipModeTypeId)
        try values.encode(autoplayPreviews, forKey: .autoplayPreviews)
        try values.encode(keepScreenOn, forKey: .keepScreenOn)
        try values.encode(secondSubtitleLanguage, forKey: .secondSubtitleLanguage)
    }
}
