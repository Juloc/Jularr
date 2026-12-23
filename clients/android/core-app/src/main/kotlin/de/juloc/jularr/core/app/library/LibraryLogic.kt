package de.juloc.jularr.core.app.library

import de.juloc.jularr.core.api.catalog.TvCatalogV1Filters
import de.juloc.jularr.core.app.media.ActiveFilter
import de.juloc.jularr.core.app.media.ContentFilter
import de.juloc.jularr.core.app.media.GenreFilter
import de.juloc.jularr.core.app.media.MediaTypes
import de.juloc.jularr.core.app.media.RemovableFilter
import de.juloc.jularr.core.app.media.YearSpan

/** The orders the server knows for the library. */
enum class LibrarySort(val id: Int) { ADDED(1), TITLE(2), YEAR(3), RATING(5) }

/** The server's watched state; [stateId] null asks for all. */
enum class LibrarySeen(val stateId: Int?) { ALL(null), UNSEEN(1), SEEN(3) }

data class LibraryQuery(
    val type: ContentFilter = ContentFilter.ALL,
    /** The library wants one of the genres in [GenreFilter.with], not all of them. */
    val genres: GenreFilter<String> = GenreFilter(),
    val years: YearSpan = YearSpan(),
    /** On the cards' scale of ten. */
    val minimumRating: Double? = null,
    val sort: LibrarySort = LibrarySort.ADDED,
    val seen: LibrarySeen = LibrarySeen.ALL,
) {
    init {
        require(minimumRating == null || minimumRating in 0.0..10.0)
    }

    /** A genre of one type may not exist in another. */
    fun withType(next: ContentFilter): LibraryQuery = if (next == type) this else copy(type = next, genres = GenreFilter())

    fun nextGenre(genre: String): LibraryQuery = copy(genres = genres.next(genre))

    /** Everything off and the first order; the type stays. */
    fun reset(): LibraryQuery = LibraryQuery(type)

    /** For a screen that offers one genre. */
    val genre: String? get() = genres.with.singleOrNull()

    fun withGenre(next: String?): LibraryQuery = copy(genres = GenreFilter(setOfNotNull(next)))

    /** Which media the type asks for, without the other filters. */
    fun typeFilters(): TvCatalogV1Filters = videoFilters(type)

    fun filters(): TvCatalogV1Filters =
        typeFilters().copy(
            progressStateId = seen.stateId, genres = genres.with.sorted(), excludedGenres = genres.without.sorted(),
            releaseYearFrom = years.from, releaseYearTo = years.to, minimumRating = minimumRating,
        )
}

/** What is on, genres first; the order is no filter. */
fun activeFilters(query: LibraryQuery): List<RemovableFilter<String, LibraryQuery>> = buildList {
    fun without(genre: String) = query.copy(genres = query.genres.cleared(genre))
    query.genres.with.forEach { add(RemovableFilter(ActiveFilter.With(it), without(it))) }
    query.genres.without.forEach { add(RemovableFilter(ActiveFilter.Without(it), without(it))) }
    if (!query.years.isAny) add(RemovableFilter(ActiveFilter.Years(query.years), query.copy(years = YearSpan())))
    query.minimumRating?.let { add(RemovableFilter(ActiveFilter.MinimumRating(it), query.copy(minimumRating = null))) }
    if (query.seen != LibrarySeen.ALL) {
        add(RemovableFilter(ActiveFilter.Seen(query.seen == LibrarySeen.SEEN), query.copy(seen = LibrarySeen.ALL)))
    }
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
