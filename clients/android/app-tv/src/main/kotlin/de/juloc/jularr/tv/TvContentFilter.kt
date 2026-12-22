package de.juloc.jularr.tv

enum class TvContentFilter(val labelRes: Int) {
    ALL(R.string.tv_home_filter_all),
    ANIME(R.string.tv_home_filter_anime),
    SERIES(R.string.tv_home_filter_series),
    MOVIES(R.string.tv_home_filter_movies),
    ;

    fun includes(animeFormat: String?): Boolean {
        val movie = animeFormat.equals("MOVIE", ignoreCase = true) ||
            animeFormat.equals("ANIME_MOVIE", ignoreCase = true)
        return when (this) {
            ALL -> true
            // TV and OVA are anime formats; an ordinary series is named SERIES.
            ANIME -> animeFormat == "ANIME" || animeFormat == "ANIME_MOVIE" ||
                animeFormat == "TV" || animeFormat == "OVA"
            SERIES -> !movie
            MOVIES -> movie
        }
    }
}
