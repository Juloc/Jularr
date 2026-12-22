package de.juloc.jularr.core.app.library

import de.juloc.jularr.core.api.catalog.TvCatalogV1Filters
import de.juloc.jularr.core.app.media.ContentFilter
import de.juloc.jularr.core.app.media.MediaTypes

/** The orders the server knows for the library. */
enum class LibrarySort(val id: Int) { ADDED(1), TITLE(2), YEAR(3) }

/** The server's watched state; [stateId] null asks for all. */
enum class LibrarySeen(val stateId: Int?) { ALL(null), UNSEEN(1), SEEN(3) }

data class LibraryQuery(
    val type: ContentFilter = ContentFilter.ALL,
    val genre: String? = null,
    val sort: LibrarySort = LibrarySort.ADDED,
    val seen: LibrarySeen = LibrarySeen.ALL,
) {
    /** A genre of one type may not exist in another. */
    fun withType(next: ContentFilter): LibraryQuery = if (next == type) this else copy(type = next, genre = null)

    /** Which media the type asks for, without the other filters. */
    fun typeFilters(): TvCatalogV1Filters = videoFilters(type)

    fun filters(): TvCatalogV1Filters =
        typeFilters().copy(progressStateId = seen.stateId, genres = listOfNotNull(genre))
}

/** The server's filter for films, series and anime; anime is a subtype of both. */
fun videoFilters(type: ContentFilter): TvCatalogV1Filters = when (type) {
    ContentFilter.MOVIES -> TvCatalogV1Filters(mediaTypeIds = listOf(MediaTypes.MOVIE))
    ContentFilter.SERIES -> TvCatalogV1Filters(mediaTypeIds = listOf(MediaTypes.SERIES))
    ContentFilter.ANIME -> TvCatalogV1Filters(mediaSubtypeIds = listOf(MediaTypes.ANIME))
    ContentFilter.ALL -> TvCatalogV1Filters(
        mediaTypeIds = listOf(MediaTypes.MOVIE, MediaTypes.SERIES), mediaSubtypeIds = listOf(MediaTypes.ANIME),
    )
}
