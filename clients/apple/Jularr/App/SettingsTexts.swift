import Foundation

/// The words of the settings and the person page.
extension Texts {
    static var titles: String { text("Titel", "Titles") }
    static var personEmpty: String {
        text("Keine Filme oder Serien dieser Person in der Bibliothek.", "No films or series of this person in the library.",
             key: "tv.person_no_local_works")
    }
    static var personTitlesUnreachable: String {
        text("Die Titel lassen sich gerade nicht laden.", "The titles cannot be loaded right now.", key: "tv.person_titles_unreachable")
    }

    static func personRole(_ line: PersonRoles) -> String {
        [line.role.map(roleName), line.credit].compactMap { $0 }.joined(separator: " · ")
    }

    private static func roleName(_ role: PersonRole) -> String {
        switch role {
        case .actor: text("Schauspiel", "Actor", key: "tv.person_role_actor")
        case .guest: text("Gastrolle", "Guest star", key: "tv.person_role_guest")
        case .director: text("Regie", "Director", key: "tv.person_role_director")
        case .writer: text("Drehbuch", "Writer", key: "tv.person_role_writer")
        case .composer: text("Musik", "Music", key: "tv.person_role_music")
        case .creator: text("Idee", "Creator", key: "tv.person_role_idea")
        case .author: text("Autor", "Author", key: "tv.person_role_author")
        case .illustrator: text("Illustration", "Illustrator", key: "tv.person_role_illustrator")
        case .artist: text("Kunst", "Art", key: "tv.person_role_art")
        case .developer: text("Entwicklung", "Developer", key: "tv.person_role_developer")
        case .narrator: text("Stimme", "Voice", key: "tv.person_role_voice")
        case .translator: text("Übersetzung", "Translator", key: "tv.person_role_translator")
        }
    }

    static var appearance: String { text("Darstellung", "Appearance", key: "tv.settings_appearance") }
    static var appearanceMode: String { text("Erscheinungsbild", "Mode") }
    static var accentColour: String { text("Akzentfarbe", "Accent colour", key: "tv.settings_accent") }

    static func appearanceName(_ choice: AppearanceChoice) -> String {
        switch choice {
        case .automatic: automatic
        case .light: text("Hell", "Light", key: "tv.settings_mode_light")
        case .dark: text("Dunkel", "Dark", key: "tv.settings_mode_dark")
        }
    }

    static func accentName(_ choice: AccentChoice) -> String {
        switch choice {
        case .neutral: text("Neutral", "Neutral")
        case .blue: text("Blau", "Blue")
        case .violet: text("Violett", "Violet")
        case .teal: text("Türkis", "Teal")
        case .pink: text("Pink", "Pink")
        case .gold: text("Gold", "Gold")
        }
    }

    static var playback: String { text("Wiedergabe", "Playback", key: "tv.settings_playback") }
    static var playbackSpeed: String { text("Geschwindigkeit", "Speed", key: "tv.settings_playback_speed") }
    static var languagesAndSubtitles: String {
        text("Sprachen und Untertitel", "Languages and subtitles", key: "tv.settings_languages")
    }
    static var language: String { text("Sprache", "Language", key: "tv.settings_language") }
    static var originalAudio: String { text("Originalton", "Original audio", key: "tv.settings_original_audio") }
    static var sameAsApp: String { text("Wie die App", "Same as the app") }
    static var subtitleWhen: String { text("Anzeigen", "Show") }
    static var subtitleLook: String { text("Aussehen", "Style") }

    /// The server's subtitle modes.
    static func subtitleModeName(_ mode: Int) -> String {
        switch mode {
        case 1: text("Nie", "Never")
        case 2: text("Nur fremdsprachige Dialoge", "Foreign speech only", key: "tv.player_subtitle_forced")
        case 3: text("Immer", "Always", key: "tv.settings_subtitle_always")
        default: text("Bei fremdsprachigem Ton", "Only for foreign audio", key: "tv.settings_subtitle_foreign")
        }
    }

    static var devices: String { text("Geräte", "Devices") }
    static var thisDevice: String { text("Dieses Gerät", "This device") }
    static var otherDevices: String { text("Andere Geräte", "Other devices") }
    static var noOtherDevices: String { text("Sonst ist kein Gerät angemeldet.", "No other device is signed in.") }
    static var browser: String { text("Browser", "Browser", key: "tv.settings_sessions_browser") }
    static var devicesUnreachable: String {
        text("Die Geräte lassen sich gerade nicht laden.", "The devices cannot be loaded right now.")
    }

    static func signedInSince(_ date: Date) -> String {
        text("Angemeldet seit {0}", "Signed in since {0}", date.formatted(.dateTime.day().month(.wide).year().locale(locale)))
    }

    static func signOutDevice(_ name: String) -> String { text("„{0}“ abmelden?", "Sign out “{0}”?", name) }

    static var statistics: String { text("Statistik", "Statistics", key: "tv.settings_statistics") }
    static var statisticsUnreachable: String {
        text("Die Statistik konnte nicht geladen werden.", "The statistics could not be loaded.", key: "tv.settings_statistics_failed")
    }
    static var nothingWatched: String {
        text("In dieser Zeit hast du nichts geschaut.", "You watched nothing in this time.")
    }

    static func rangeName(_ range: StatisticsRange) -> String {
        switch range {
        case .week: text("Woche", "Week")
        case .month: text("Monat", "Month")
        case .year: text("Jahr", "Year")
        }
    }

    static var statsWatched: String { text("geschaut", "watched", key: "tv.settings_stats_watched") }
    static var statsEpisodes: String { text("Folgen gesehen", "episodes finished", key: "tv.settings_stats_episodes") }
    static var statsFilms: String { text("Filme gesehen", "films finished", key: "tv.settings_stats_films") }
    static var mostWatched: String { text("Am meisten geschaut", "Most watched") }

    /// "7 h 20 min", or only the part there is.
    static func watchTime(_ time: WatchTime) -> String {
        if time.hours == 0 { return text("{0} Min.", "{0} min", "\(time.minutes)") }
        if time.minutes == 0 { return text("{0} h", "{0} h", "\(time.hours)") }
        return text("{0} h {1}", "{0} h {1}", "\(time.hours)", "\(time.minutes)")
    }

    static var serverAndInfo: String { text("Server und Info", "Server and info") }
    static var serverLabel: String { text("Server", "Server", key: "tv.settings_server") }
    static var appVersion: String { text("App-Version", "App version") }
    static var settingsUnreachable: String {
        text("Die Einstellungen konnten nicht geladen werden.", "Settings could not be loaded.", key: "tv.settings_unreachable")
    }
    static var saveFailed: String {
        text("Die Einstellung konnte nicht gespeichert werden.", "The setting could not be saved.", key: "tv.settings_save_failed")
    }
}
