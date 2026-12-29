import Foundation
import Synchronization

/// The app's words. Where the server has one of its `tv.` or `media.` keys that says the same, it wins;
/// German and English are built in for the rest and for the time before the server answered.
enum Texts {
    private static let server = Mutex<[String: String]>([:])

    static func use(_ texts: [String: String]) {
        server.withLock { $0 = texts }
    }

    static var german: Bool { Locale.preferredLanguages.first?.hasPrefix("de") ?? false }
    static var locale: Locale { Locale(identifier: german ? "de_DE" : "en_US") }

    /// `{0}`, `{1}` are replaced by the arguments.
    static func text(_ de: String, _ en: String, key: String? = nil, _ arguments: String...) -> String {
        var result = key.flatMap { key in server.withLock { $0[key] } } ?? (german ? de : en)
        for (index, argument) in arguments.enumerated() {
            result = result.replacingOccurrences(of: "{\(index)}", with: argument)
        }
        return result
    }

    static var start: String { text("Start", "Home") }
    static var library: String { text("Bibliothek", "Library") }
    static var watchlist: String { text("Favoriten", "Favorites", key: "tv.favorites_title") }
    static var search: String { text("Suche", "Search") }
    static var all: String { text("Alle", "All", key: "tv.home_filter_all") }
    static var movies: String { text("Filme", "Movies", key: "tv.home_filter_movies") }
    static var series: String { text("Serien", "Series", key: "tv.home_filter_series") }
    static var anime: String { text("Anime", "Anime", key: "tv.home_filter_anime") }
    static var oneMovie: String { text("Film", "Movie", key: "tv.home_format_movie") }
    static var oneSeries: String { text("Serie", "Series", key: "tv.home_format_series") }
    static var filter: String { text("Filter", "Filter", key: "tv.home_button_filter") }

    static var continueWatching: String { text("Weiterschauen", "Continue watching", key: "tv.home_row_continue_watching") }
    static var requested: String { text("Angefragt", "Requested", key: "tv.home_row_requested") }
    static var topTen: String { text("Top 10 heute", "Top 10 today", key: "tv.home_row_top_ten") }
    static var forYou: String { text("Für dich", "For you", key: "tv.home_row_for_you") }
    static var recent: String { text("Zuletzt hinzugefügt", "Recently added", key: "tv.home_row_recent") }
    static var seriesRow: String { text("Serien & Anime", "Series & anime", key: "tv.home_row_series") }
    static var moviesRow: String { text("Filme", "Films", key: "tv.home_row_movies") }

    static func feed(type: Int, isMovie: Bool, isAnime: Bool) -> String {
        let (rank, de, en) = switch type {
        case 1: ("trending", "Angesagte", "Trending")
        case 2: ("popular", "Beliebte", "Popular")
        case 3: ("new", "Neue", "New")
        default: ("upcoming", "Kommende", "Upcoming")
        }
        let (kind, germanKind, englishKind) = isAnime ? ("anime", "Anime", "anime")
            : isMovie ? ("movies", "Filme", "films") : ("series", "Serien", "series")
        return text("\(de) \(germanKind)", "\(en) \(englishKind)", key: "tv.home_feed_\(rank)_\(kind)")
    }

    static var play: String { text("Abspielen", "Play", key: "tv.home_hero_play") }
    static var resume: String { text("Fortsetzen", "Resume", key: "tv.episode_resume") }
    static var details: String { text("Details", "Details", key: "tv.home_hero_details") }
    static var favorite: String { text("Favorit", "Favorite") }

    static func toggleFavorite(_ isFavorite: Bool) -> String {
        isFavorite ? text("Aus Favoriten entfernen", "Remove from favorites", key: "media.favorites.remove")
            : text("Zu Favoriten hinzufügen", "Add to favorites", key: "media.favorites.add")
    }
    static var removeFromContinue: String { text("Aus „Weiterschauen“ entfernen", "Remove from Continue Watching", key: "tv.home_menu_remove") }
    static var load: String { text("Laden", "Load", key: "tv.details_load") }
    static var cancel: String { text("Abbrechen", "Cancel", key: "tv.details_cancel") }
    static var loading: String { text("Lädt", "Loading") }
    static var searching: String { text("Wird gesucht …", "Searching …", key: "tv.details_searching") }
    static var awaiting: String { text("Angefragt", "Requested", key: "tv.details_requested") }
    static var ready: String { text("Fertig", "Ready") }
    static var nowhere: String { text("Nicht gefunden", "Not found", key: "tv.details_nowhere") }
    static var missing: String { text("Fehlt", "Missing") }
    static var otherLanguage: String { text("Andere Sprache", "Another language") }
    static var notify: String { text("Benachrichtigen", "Notify me", key: "tv.details_notify") }

    static func languageName(_ code: String) -> String {
        let bare = Language.code(code)
        return Locale(identifier: german ? "de" : "en").localizedString(forLanguageCode: bare) ?? bare.uppercased()
    }

    static func notIn(_ code: String) -> String {
        text("Nicht auf {0}", "Not in {0}", key: "tv.details_not_in_language", languageName(code))
    }

    static func loadIn(_ code: String) -> String {
        text("{0} laden", "Load {0}", key: "tv.details_load_language", languageName(code))
    }

    static func loadingPercent(_ percent: Int?) -> String {
        guard let percent else { return loading }
        return text("Lädt · {0} %", "Loading · {0} %", key: "tv.details_downloading", "\(percent)")
    }

    static var season: String { text("Staffel", "Season", key: "apple.title_season") }
    static func seasonName(_ number: Int) -> String { text("Staffel {0}", "Season {0}", key: "tv.player_season", "\(number)") }

    static func seasons(_ count: Int) -> String {
        count == 1 ? text("1 Staffel", "1 season") : text("{0} Staffeln", "{0} seasons", key: "tv.anime_seasons_count", "\(count)")
    }

    static func minutes(_ count: Int) -> String { text("{0} Min.", "{0} min", key: "tv.details_minutes", "\(count)") }
    static func episode(_ number: String) -> String { text("Folge {0}", "Episode {0}", key: "tv.details_episode", number) }
    static func place(season: String, episode: String) -> String { text("S{0} F{1}", "S{0} E{1}", key: "tv.home_resume_place", season, episode) }

    /// "S2 E4 · 20 min left", or only what is known of it.
    static func resumeLine(_ resume: Resume) -> String {
        let left = resume.secondsLeft.map {
            text("Noch {0} Min.", "{0} min left", key: "tv.home_fact_minutes_left", "\(TimeText.minutesLeft(seconds: $0))")
        }
        return [resume.label.isEmpty ? nil : resume.label, left].compactMap { $0 }.joined(separator: " · ")
    }

    static var cast: String { text("Mitwirkende", "Cast & crew", key: "tv.credits_title") }
    static var related: String { text("Ähnliche Titel", "Similar titles", key: "tv.details_related") }

    static var nothingThere: String { text("Hier ist noch nichts.", "Nothing here yet.", key: "tv.library_empty") }
    static var unreachable: String { text("Server nicht erreichbar.", "Server not reachable.", key: "tv.home_error_unreachable") }
    static var stale: String {
        text("Server nicht erreichbar. Angezeigt wird der letzte Stand.", "Server not reachable. Showing the last known state.",
             key: "tv.home_error_unreachable_stale")
    }
    static var notAllowed: String {
        text("Die Bibliothek ist für diesen Account nicht freigegeben.", "The library is not enabled for this account.",
             key: "tv.home_error_not_allowed")
    }
    static var tryAgain: String { text("Erneut versuchen", "Try again", key: "tv.home_retry") }
    static var detailsFailed: String { text("Dieser Titel konnte nicht geladen werden.", "This title could not be loaded.", key: "tv.details_error") }
    static var actionFailed: String {
        text("Das hat nicht geklappt. Bitte noch einmal versuchen.", "That did not work. Please try again.", key: "tv.details_request_failed")
    }
    static var ok: String { text("OK", "OK") }

    static var account: String { text("Account", "Account") }
    static var switchAccount: String { text("Account wechseln", "Switch account", key: "tv.settings_switch_account") }
    static var signOut: String { text("Abmelden", "Sign out", key: "tv.profile_sign_out") }

    static func skip(_ kind: PlaybackMarker.Kind) -> String {
        switch kind {
        case .intro: text("Intro überspringen", "Skip intro", key: "tv.player_skip_intro")
        case .recap: text("Rückblick überspringen", "Skip recap", key: "tv.player_skip_recap")
        case .credits: text("Abspann überspringen", "Skip credits", key: "tv.player_skip_credits")
        case .preview: text("Vorschau überspringen", "Skip preview", key: "tv.player_skip_preview")
        }
    }

    static var nextEpisode: String { text("Nächste Folge", "Next episode", key: "tv.player_next") }
    static func nextEpisodeIn(_ seconds: Int) -> String {
        text("Nächste Folge in {0} Sek.", "Next episode in {0} s", key: "tv.player_next_in", "\(seconds)")
    }
    static var close: String { text("Schließen", "Close", key: "tv.player_close") }
    static var position: String { text("Position im Video", "Position in the video", key: "apple.player_position") }
    static var chapters: String { text("Kapitel", "Chapters", key: "tv.player_chapters") }
    static func chapter(_ number: Int) -> String { text("Kapitel {0}", "Chapter {0}", key: "tv.player_chapter", "\(number)") }
    static var audio: String { text("Ton", "Audio", key: "tv.player_audio") }
    static var subtitles: String { text("Untertitel", "Subtitles", key: "tv.player_subtitles") }
    static var speed: String { text("Tempo", "Speed", key: "apple.player_speed") }
    static var off: String { text("Aus", "Off", key: "tv.player_off") }
    static var pause: String { text("Pause", "Pause", key: "tv.player_pause") }

    /// The flag and language, with the track's own name or "forced" behind it.
    static func track(_ track: PlaybackTrack, number: Int) -> String {
        let named = track.language.map { Flags.named($0, languageName($0)) }
            ?? track.title ?? text("Spur {0}", "Track {0}", key: "apple.player_track", "\(number)")
        var extra = track.language == nil ? nil : track.title
        if track.isForced { extra = text("Nur fremdsprachige Dialoge", "Foreign speech only", key: "tv.player_subtitle_forced") }
        return extra.map { "\(named) · \($0)" } ?? named
    }

    static func episodeLine(_ item: PlaybackItem, season: Decimal, episode: Decimal) -> String {
        [place(season: "\(season)", episode: "\(episode)"), item.unitTitle].compactMap { $0 }.joined(separator: " · ")
    }

    static func waking(_ attempt: Int, of maximum: Int) -> String {
        text("Festplatte wird gestartet … ({0} von {1})", "Starting the disk … ({0} of {1})",
             key: "tv.playback_waking", "\(attempt)", "\(maximum)")
    }

    static var playbackFailed: String { text("Dieser Titel konnte nicht abgespielt werden.", "This title could not be played.", key: "apple.player_failed") }

    static func playbackError(_ error: APIError) -> String {
        switch error {
        case .server(_, "storage_waking"?):
            text("Die Festplatte startet noch. Versuch es gleich noch einmal.", "The disk is still starting. Try again in a moment.", key: "tv.playback_storage_waking")
        case .server(_, "storage_unavailable"?):
            text("Die Festplatte des Servers ist nicht erreichbar.", "The server's disk is not reachable.",
                 key: "tv.playback_storage_unavailable")
        case .server(_, "playback_capacity_exhausted"?):
            text("Der Server ist ausgelastet.", "The server is busy.", key: "apple.player_server_busy")
        case .server(_, "playback_conversion_unavailable"?):
            text("Der Server kann dieses Video nicht umwandeln.", "The server cannot convert this video.", key: "apple.player_no_conversion")
        case .notFound:
            text("Für diesen Titel gibt es noch keine Datei.", "There is no file for this title yet.",
                 key: "tv.playback_missing_text")
        case .forbidden:
            text("Abspielen ist für diesen Account nicht freigegeben.", "Playback is not enabled for this account.", 
                 key: "apple.player_not_allowed")
        case .unreachable, .insecure, .noTLS: unreachable
        default: playbackFailed
        }
    }
    static var back: String { text("10 Sekunden zurück", "Back 10 seconds", key: "apple.player_back_10") }
    static var forward: String { text("30 Sekunden vor", "Forward 30 seconds", key: "apple.player_forward_30") }
    static var pip: String { text("Bild in Bild", "Picture in picture", key: "apple.player_pip") }
    static var filterTitle: String { text("Filter", "Filter") }
    static var sort: String { text("Sortieren nach", "Sort by") }
    static var sortAdded: String { text("Zuletzt hinzugefügt", "Recently added", key: "tv.library_sort_added") }
    static var sortTitle: String { text("Titel", "Title", key: "tv.library_sort_title") }
    static var sortYear: String { text("Jahr", "Year", key: "tv.library_sort_year") }
    static var seenHeader: String { text("Status", "Status") }
    static var seenAll: String { text("Alle", "All", key: "tv.library_seen_all") }
    static var unwatched: String { text("Ungesehen", "Unwatched", key: "tv.library_seen_unwatched") }
    static var watched: String { text("Gesehen", "Watched", key: "tv.library_seen_watched") }
    static var genre: String { text("Genre", "Genre", key: "tv.library_genre") }
    static var anyGenre: String { text("Alle Genres", "All genres", key: "tv.library_any_genre") }
    static var anyLanguage: String { text("Alle Sprachen", "All languages") }
    static var resetFilters: String { text("Filter zurücksetzen", "Reset filters", key: "tv.search_reset") }
    static var done: String { text("Fertig", "Done") }
    static var nothingForFilter: String { text("Keine passenden Titel.", "No matching titles.") }
    static var libraryUnreachable: String {
        text("Die Bibliothek ist gerade nicht erreichbar.", "The library is not reachable right now.", key: "tv.library_unreachable")
    }
    static func removeFilter(_ name: String) -> String { text("Filter „{0}“ entfernen", "Remove filter “{0}”", name) }

    static var watchlistHere: String { text("Verfügbar", "Available", key: "tv.favorites_available") }
    static func tag(_ tag: CoverTag) -> String {
        switch tag {
        case .available: watchlistHere
        case .episodes(let here, let total): "\(here) / \(total)"
        }
    }

    /// The tag as VoiceOver says it with the cover.
    static func spokenTag(_ tag: CoverTag) -> String {
        switch tag {
        case .available: watchlistHere
        case .episodes(let here, let total):
            text("{0} von {1} Folgen verfügbar", "{0} of {1} episodes available", "\(here)", "\(total)")
        }
    }

    static var watchlistMissing: String { text("Fehlt", "Missing", key: "tv.favorites_missing") }
    static var watchlistEmpty: String { text("Du hast noch keine Favoriten.", "You have no favorites yet.", key: "media.favorites.empty") }
    static var viewEmpty: String { text("Keine passenden Titel.", "No matching titles.", key: "tv.favorites_filter_empty") }
    static var requestedEmpty: String { text("Keine offenen Anfragen.", "No open requests.", key: "tv.favorites_requested_empty") }
    static var watchlistUnreachable: String {
        text("Die Favoriten sind gerade nicht erreichbar.", "Favorites are not reachable right now.",
             key: "tv.favorites_unreachable")
    }

    static var searchPrompt: String { text("Titel suchen", "Search titles", key: "tv.search_placeholder") }
    static var nothingFound: String { text("Nichts gefunden.", "Nothing found.", key: "tv.search_nothing") }
    static var searchUnreachable: String {
        text("Die Suche ist gerade nicht erreichbar.", "Search is not reachable right now.", key: "tv.search_unreachable")
    }
    static var onlyOwn: String {
        text("Der Online-Katalog ist nicht erreichbar. Angezeigt werden nur Titel aus deiner Bibliothek.",
             "The online catalog is not reachable. Showing only titles from your library.", key: "tv.search_only_own")
    }
    static var inLibrary: String { text("In deiner Bibliothek", "In your library") }
    static var notYetThere: String { text("Noch nicht in deiner Bibliothek", "Not in your library yet") }
    static var popular: String { text("Gerade beliebt", "Popular right now") }
    static var recentSearches: String { text("Letzte Suchen", "Recent searches") }
    static var clear: String { text("Löschen", "Clear") }
    static var remove: String { text("Entfernen", "Remove", key: "tv.favorites_remove") }
}
