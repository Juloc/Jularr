/// The German words of the demo app, in one place. Real texts come from the server later.
enum Texts {
    static let start = "Start", library = "Bibliothek", watchlist = "Merkliste", search = "Suche"
    static let all = "Alle", movies = "Filme", series = "Serien", anime = "Anime", filter = "Anzeigen"
    static let continueWatching = "Weiterschauen", requested = "Angefragt", topTen = "Top 10 heute", recent = "Zuletzt hinzugefügt"
    static let play = "Abspielen", resume = "Fortsetzen", details = "Details", remember = "Merken", removeFromContinue = "Aus Weiterschauen entfernen"
    static let load = "Laden", cancel = "Abbrechen", loading = "Lädt", searching = "Sucht …", ready = "Fertig"
    static let notGerman = "Nicht auf Deutsch", nowhere = "Nirgends gefunden", missing = "Fehlt"
    static let otherLanguage = "Andere Sprache", english = "Englisch", japanese = "Japanisch mit Untertiteln", notify = "Benachrichtigen"
    static let season = "Staffel", seasons = "Staffeln", episodes = "Folgen", minutes = "Min.", cast = "Mitwirkende", related = "Verwandte Titel"
    static let skipIntro = "Intro überspringen", nextEpisode = "Nächste Folge", close = "Schließen"
    static let chapters = "Kapitel", audio = "Ton", subtitles = "Untertitel", speed = "Tempo", off = "Aus"
    static let pause = "Pause", back = "10 Sekunden zurück", forward = "10 Sekunden vor", pip = "Bild in Bild"
    static let comingSoon = "Kommt bald", noServer = "Noch kein Server", noServerHint = "Die Verbindung zum Server folgt."

    static func loadingPercent(_ percent: Int) -> String { "\(loading) · \(percent) %" }
}
