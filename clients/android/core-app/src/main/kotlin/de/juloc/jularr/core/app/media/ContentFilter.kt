package de.juloc.jularr.core.app.media

/** The pills above the home rows and the library. */
enum class ContentFilter {
    ALL,
    MOVIES,
    SERIES,
    ANIME,
    ;

    fun includes(animeFormat: String?): Boolean {
        val movie = animeFormat.equals("MOVIE", ignoreCase = true) || animeFormat.equals("ANIME_MOVIE", ignoreCase = true)
        return when (this) {
            ALL -> true
            ANIME -> animeFormat == "ANIME" || animeFormat == "ANIME_MOVIE" || animeFormat == "TV" || animeFormat == "OVA"
            SERIES -> !movie
            MOVIES -> movie
        }
    }
}
