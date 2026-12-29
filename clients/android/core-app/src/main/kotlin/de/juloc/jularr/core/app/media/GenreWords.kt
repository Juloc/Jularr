package de.juloc.jularr.core.app.media

/*
 * The library names genres as the metadata sources wrote them, in the server's language: TMDB's words in German or English,
 * TheTVDB's and AniList's in English. Where a word means one of the server's genre ids, the app can show that genre's own
 * name and icon; other words stay as they are.
 */
private val GenreWords: Map<String, Int> = buildMap {
    fun genre(id: Int, vararg words: String) = words.forEach { put(it, id) }
    genre(1, "action")
    genre(2, "adventure", "abenteuer")
    genre(3, "comedy", "komödie")
    genre(4, "drama")
    genre(5, "ecchi")
    genre(6, "fantasy")
    genre(7, "hentai")
    genre(8, "horror")
    genre(9, "mahou shoujo")
    genre(10, "mecha")
    genre(11, "music", "musik")
    genre(12, "mystery")
    genre(13, "psychological")
    genre(14, "romance", "liebesfilm", "romantik")
    genre(15, "science fiction", "sci-fi", "science-fiction")
    genre(16, "slice of life")
    genre(17, "sports", "sport")
    genre(18, "supernatural")
    genre(19, "thriller")
    genre(20, "animation")
    genre(21, "crime", "krimi")
    genre(22, "documentary", "dokumentarfilm", "dokumentation")
    genre(23, "family", "familie")
    genre(24, "history", "historie", "geschichte")
    genre(25, "tv movie", "tv-film")
    genre(26, "war", "kriegsfilm", "krieg")
    genre(27, "western")
    genre(28, "kids", "children", "kinder")
    genre(29, "news", "nachrichten")
    genre(30, "reality")
    genre(31, "soap")
    genre(32, "talk", "talk show")
    genre(33, "politics", "politik")
}

/** The server's genre id a word means; null for a word of its own. */
fun genreIdOfWord(word: String): Int? = GenreWords[word.trim().lowercase()]

/** For a word that joins two genres ("Action & Adventure"): the first of them, to show its icon. */
fun firstGenreIdOfWord(word: String): Int? = genreIdOfWord(word) ?: genreIdOfWord(word.substringBefore(" & "))

/** One entry per genre: words that mean the same id stay together, in the order they first appear. */
fun sameGenres(words: List<String>): List<List<String>> = words.groupBy { genreIdOfWord(it) ?: it }.values.toList()
