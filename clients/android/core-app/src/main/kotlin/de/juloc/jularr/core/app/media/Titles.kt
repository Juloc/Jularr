package de.juloc.jularr.core.app.media

/** The media ids of the server that this app shows. */
object MediaTypes {
    const val MOVIE = 1
    const val SERIES = 2
    /** A media subtype. */
    const val ANIME = 1

    fun isVideo(mediaTypeId: Int): Boolean = mediaTypeId == MOVIE || mediaTypeId == SERIES
}

enum class TitleFormat {
    SERIES,
    ANIME,
    MOVIE,
    ANIME_MOVIE,
    ;

    val isMovie: Boolean get() = this == MOVIE || this == ANIME_MOVIE

    companion object {
        fun of(mediaTypeId: Int, mediaSubtypeId: Int?): TitleFormat = when {
            mediaTypeId == MediaTypes.MOVIE && mediaSubtypeId == MediaTypes.ANIME -> ANIME_MOVIE
            mediaTypeId == MediaTypes.MOVIE -> MOVIE
            mediaSubtypeId == MediaTypes.ANIME -> ANIME
            else -> SERIES
        }
    }
}

fun ContentFilter.includes(format: TitleFormat): Boolean = includes(format.name)
