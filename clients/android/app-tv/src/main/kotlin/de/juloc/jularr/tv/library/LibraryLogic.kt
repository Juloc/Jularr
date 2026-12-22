package de.juloc.jularr.tv.library

import de.juloc.jularr.core.api.catalog.TvCatalogV1Filters
import de.juloc.jularr.tv.TvContentFilter

/** The orders the server's Library offers, with its LibrarySortType ids. It has none by rating. */
internal enum class LibrarySort(val id: Int) { ADDED(1), TITLE(2), YEAR(3) }

/** Watched or not, with the server's ProgressStateType ids; a title started but not finished is only in ALL. */
internal enum class LibrarySeen(val progressStateId: Int?) { ALL(null), UNSEEN(1), SEEN(3) }

internal data class LibraryFilter(
    /** ALL means no type pill is chosen: films, series and anime together. */
    val type: TvContentFilter = TvContentFilter.ALL,
    val genre: String? = null,
    val sort: LibrarySort = LibrarySort.ADDED,
    val seen: LibrarySeen = LibrarySeen.ALL,
) {
    /** Choosing the chosen type again takes it off; another type has other genres, so the genre goes. */
    fun withType(chosen: TvContentFilter): LibraryFilter =
        copy(type = if (chosen == type) TvContentFilter.ALL else chosen, genre = null)
}

internal object LibraryLogic {
    private const val MOVIE = 1
    private const val SERIES = 2
    private const val ANIME = 1

    /**
     * The server lists a type without its subtypes and a subtype across types: Films and Series leave anime out, Anime holds its
     * films too, and no choice asks for all three.
     */
    fun types(type: TvContentFilter): TvCatalogV1Filters = when (type) {
        TvContentFilter.MOVIES -> TvCatalogV1Filters(mediaTypeIds = listOf(MOVIE))
        TvContentFilter.SERIES -> TvCatalogV1Filters(mediaTypeIds = listOf(SERIES))
        TvContentFilter.ANIME -> TvCatalogV1Filters(mediaSubtypeIds = listOf(ANIME))
        TvContentFilter.ALL -> TvCatalogV1Filters(mediaTypeIds = listOf(MOVIE, SERIES), mediaSubtypeIds = listOf(ANIME))
    }

    fun query(filter: LibraryFilter): TvCatalogV1Filters = types(filter.type).copy(
        progressStateId = filter.seen.progressStateId,
        genres = listOfNotNull(filter.genre),
    )
}
