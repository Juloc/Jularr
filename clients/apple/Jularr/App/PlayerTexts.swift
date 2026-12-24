import Foundation

struct FactRow: Identifiable {
    let label: String
    let value: String

    var id: String { label }
}

/// The words of the player's settings.
extension Texts {
    static var settings: String { text("Einstellungen", "Settings", key: "tv.player_settings") }

    static var pictureQuality: String { text("Bildqualität", "Picture quality", key: "tv.player_quality") }

    static func qualityName(_ quality: PictureQuality) -> String {
        switch quality {
        case .automatic: automatic
        case .original: text("Original", "Original", key: "tv.player_quality_original")
        case .high: text("Hoch (1080p)", "High (1080p)", key: "tv.player_quality_high")
        case .saver: text("Datensparen (480p)", "Data saver (480p)", key: "apple.player_quality_saver")
        }
    }

    static var automatic: String { text("Automatisch", "Automatic", key: "tv.player_automatic") }

    static var pictureFormat: String { text("Bildformat", "Picture format", key: "tv.player_format") }

    static func formatName(_ format: VideoFormat) -> String {
        switch format {
        case .fit: text("Ganzes Bild", "Fit", key: "tv.player_format_fit")
        case .zoom: text("Bildschirm füllen", "Fill", key: "tv.player_format_zoom")
        case .stretch: text("Strecken", "Stretch", key: "tv.player_format_stretch")
        }
    }

    static var audioSync: String { text("Ton synchronisieren", "Audio sync", key: "tv.player_sync") }
    static var shift: String { text("Verschiebung", "Shift", key: "apple.player_shift") }
    static var matchTempo: String { text("Tempo anpassen", "Match tempo", key: "tv.player_sync_tempo") }
    static var reset: String { text("Zurücksetzen", "Reset", key: "tv.player_sync_reset") }

    static func tempoPreset(_ tempo: Double) -> String {
        switch tempo {
        case 1: off
        case AudioSync.palToFilm: text("25 → 23,976 Bilder/s", "25 → 23.976 frames", key: "tv.player_tempo_25_23")
        case AudioSync.filmToPal: text("23,976 → 25 Bilder/s", "23.976 → 25 frames", key: "tv.player_tempo_23_25")
        case AudioSync.fps24ToPal: text("24 → 25 Bilder/s", "24 → 25 frames", key: "tv.player_tempo_24_25")
        case AudioSync.palToFps24: text("25 → 24 Bilder/s", "25 → 24 frames", key: "tv.player_tempo_25_24")
        // A tempo set elsewhere, as the change in percent.
        default: ((tempo - 1) * 100).formatted(.number.precision(.fractionLength(1)).locale(locale)) + " %"
        }
    }

    static var subtitleStyle: String { text("Aussehen der Untertitel", "Subtitle style", key: "tv.player_style") }
    static var sizeTitle: String { text("Größe", "Size", key: "tv.player_style_size") }
    static var colourTitle: String { text("Farbe", "Colour", key: "tv.player_style_color") }
    static var background: String { text("Hintergrund", "Background", key: "tv.player_style_background") }

    static func sizeName(_ size: SubtitleStyle.Size) -> String {
        switch size {
        case .small: text("Klein", "Small", key: "tv.player_size_small")
        case .medium: text("Mittel", "Medium", key: "tv.player_size_medium")
        case .large: text("Groß", "Large", key: "tv.player_size_large")
        }
    }

    static func colourName(_ colour: SubtitleStyle.Colour) -> String {
        switch colour {
        case .white: text("Weiß", "White", key: "tv.player_color_white")
        case .yellow: text("Gelb", "Yellow", key: "tv.player_color_yellow")
        }
    }

    static var subtitleTiming: String { text("Untertitel verschieben", "Subtitle timing", key: "apple.player_subtitle_timing") }
    static var secondSubtitle: String { text("Zweiter Untertitel", "Second subtitle", key: "tv.player_subtitle_second") }

    static var adjustAudio: String { text("Anpassen", "Adjust", key: "apple.player_adjust") }
    static var look: String { text("Aussehen", "Appearance", key: "mobile.player_look") }
    static var twoPlaces: String { text("An zwei Stellen angleichen", "Match at two points", key: "mobile.player_two_points") }
    static var twoStep1: String {
        text("Verschiebe, bis der Ton passt, und merke dann diese Stelle.", "Shift until the sound fits, then mark this place.", key: "mobile.player_two_step1")
    }
    static var twoStep2: String {
        text("Spring mindestens eine Minute weiter, verschiebe, bis es passt, und übernimm.",
             "Go at least a minute further, shift until it fits, then apply.", key: "mobile.player_two_step2")
    }
    static var twoMark: String { text("Diese Stelle merken", "Mark this place", key: "mobile.player_two_mark") }
    static var twoApply: String { text("Übernehmen", "Apply", key: "mobile.player_two_apply") }
    static var twoRestart: String { text("Neu beginnen", "Start over", key: "mobile.player_two_restart") }
    static var twoTooClose: String {
        text("Die beiden Stellen liegen zu nah beieinander.", "The two places are too close together.", key: "mobile.player_two_too_close")
    }
    static var twoNoFit: String { text("Die beiden Stellen passen nicht zusammen.", "These two places do not fit together.", key: "mobile.player_two_no_fit") }
    static var rememberSync: String { text("Für diese Datei merken", "Remember for this file", key: "tv.player_sync_remember") }

    static var episodes: String { text("Folgen", "Episodes", key: "mobile.player_episodes") }
    static var playingNow: String { text("Läuft gerade", "Playing now", key: "mobile.player_playing") }
    static var preparingVideo: String { text("Video wird vorbereitet …", "Preparing the video …", key: "apple.player_preparing") }
    static var loadingMore: String { text("Es wird nachgeladen …", "Loading more …", key: "apple.player_loading_more") }

    static var introAndCredits: String { text("Intro und Abspann", "Intro and credits", key: "tv.player_skip_settings") }
    static var intro: String { text("Intro", "Intro", key: "tv.player_intro") }
    static var credits: String { text("Abspann", "Credits", key: "tv.player_credits") }

    static func skipModeName(_ mode: SkipMode) -> String {
        switch mode {
        case .off: off
        case .button: text("Button anzeigen", "Show button", key: "tv.player_skip_button")
        case .automatic: automatic
        }
    }

    static var autoplayNext: String {
        text("Nächste Folge automatisch", "Play next episode automatically", key: "tv.settings_autoplay_next")
    }

    /// The session's technical facts, only what the server knows.
    static func factRows(_ facts: PlaybackFacts) -> [FactRow] {
        let mode = switch facts.playbackModeTypeId {
        case 1: text("Originaldatei", "Original file", key: "apple.player_original_file")
        case 2: text("Ohne Qualitätsverlust angepasst", "Adapted without loss", key: "apple.player_adapted")
        default: text("Vom Server umgewandelt", "Converted by the server", key: "apple.player_converted")
        }
        let dimensions = facts.videoWidth.flatMap { width in facts.videoHeight.map { "\(width)×\($0)" } }
        let video = [facts.videoCodec?.uppercased(), dimensions, facts.bitDepth.map { "\($0) bit" }, facts.dynamicRange]
        let audio = [facts.audioCodec?.uppercased(), facts.audioChannels.map { channels($0) },
                     facts.audioLanguage.map { languageName($0) }]
        let target = [facts.targetHeight.map { "\($0)p" }, facts.videoKilobits.map { "\($0) kbit/s" },
                      facts.audioKilobits.map { "\($0) kbit/s" }, facts.encoder]
        let rate = facts.bitRate.map {
            (Double($0) / 1_000_000).formatted(.number.precision(.fractionLength(1)).locale(locale)) + " Mbit/s"
        }
        let rows: [(String, String?)] = [
            (text("Wiedergabe", "Playback", key: "tv.settings_playback"), mode),
            (text("Container", "Container", key: "apple.player_container"), facts.container?.uppercased()),
            (text("Datenrate", "Bit rate", key: "apple.player_bit_rate"), rate),
            (text("Bild", "Video", key: "apple.player_video"), joined(video)),
            (Texts.audio, joined(audio)),
            (text("Umwandlung", "Conversion", key: "apple.player_conversion"), joined(target))
        ]
        return rows.compactMap { row in row.1.map { FactRow(label: row.0, value: $0) } }
    }

    private static func joined(_ parts: [String?]) -> String? {
        let known = parts.compactMap { $0 }.filter { !$0.isEmpty }
        return known.isEmpty ? nil : known.joined(separator: " · ")
    }

    static func channels(_ count: Int) -> String {
        switch count {
        case 1: "1.0"
        case 2: "2.0"
        case 6: "5.1"
        case 8: "7.1"
        default: "\(count)"
        }
    }
}
