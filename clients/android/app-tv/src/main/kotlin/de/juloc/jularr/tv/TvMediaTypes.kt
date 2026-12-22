package de.juloc.jularr.tv

/** The server's MediaType and MediaSubtype ids the TV app plays. */
internal object TvMediaTypes {
    const val MOVIE = 1
    const val SERIES = 2
    const val ANIME = 1

    fun isVideo(mediaTypeId: Int): Boolean = mediaTypeId == MOVIE || mediaTypeId == SERIES
}
