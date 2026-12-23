package de.juloc.jularr.core.app.search

import de.juloc.jularr.core.api.catalog.TvDiscoverFilterQueryV1
import de.juloc.jularr.core.app.home.HomeCard
import de.juloc.jularr.core.app.media.ActiveFilter
import de.juloc.jularr.core.app.media.ContentFilter
import de.juloc.jularr.core.app.media.GenreFilter
import de.juloc.jularr.core.app.media.RemovableFilter
import de.juloc.jularr.core.app.media.TitleFormat
import de.juloc.jularr.core.app.media.YearSpan
import de.juloc.jularr.core.app.media.meetsRating

private const val FIRST_YEAR = 1940

/** The three Discover scopes Search reads, named as the server names them. */
enum class SearchScope(val slug: String, val format: TitleFormat) {
    MOVIES("movies", TitleFormat.MOVIE),
    SERIES("series", TitleFormat.SERIES),
    ANIME("anime", TitleFormat.ANIME),
}

/** The orders all three scopes offer, by the server's sort ids. */
enum class SearchOrder(val sortId: Int) { POPULAR(2), RATING(3), NEWEST(6), TITLE(7) }

data class SearchFilters(
    val type: ContentFilter = ContentFilter.ALL,
    val genres: GenreFilter<Int> = GenreFilter(),
    val years: YearSpan = YearSpan(),
    /** On the cards' scale of ten. */
    val minimumRating: Double? = null,
    val order: SearchOrder = SearchOrder.POPULAR,
) {
    init {
        require(minimumRating == null || minimumRating in 0.0..10.0)
    }

    /** A genre of one type may not exist in another. */
    fun withType(next: ContentFilter): SearchFilters = if (next == type) this else copy(type = next, genres = GenreFilter())

    fun nextGenre(genre: Int): SearchFilters = copy(genres = genres.next(genre))

    /** Everything off; the type stays. */
    fun reset(): SearchFilters = SearchFilters(type)

    /** For a screen that offers one genre and one year. */
    val genre: Int? get() = genres.with.singleOrNull()
    val year: Int? get() = years.single

    fun withGenre(next: Int?): SearchFilters = copy(genres = GenreFilter(setOfNotNull(next)))

    fun withYear(next: Int?): SearchFilters = copy(years = YearSpan.of(next))
}

/** What is on, genres first; the order is no filter. */
fun activeFilters(filters: SearchFilters): List<RemovableFilter<Int, SearchFilters>> = buildList {
    fun without(genre: Int) = filters.copy(genres = filters.genres.cleared(genre))
    filters.genres.with.forEach { add(RemovableFilter(ActiveFilter.With(it), without(it))) }
    filters.genres.without.forEach { add(RemovableFilter(ActiveFilter.Without(it), without(it))) }
    if (!filters.years.isAny) add(RemovableFilter(ActiveFilter.Years(filters.years), filters.copy(years = YearSpan())))
    filters.minimumRating?.let { add(RemovableFilter(ActiveFilter.MinimumRating(it), filters.copy(minimumRating = null))) }
}

/** A text search answers by relevance, so it has no order to choose. */
fun searchOrders(query: String): List<SearchOrder> = if (query.isBlank()) SearchOrder.entries else emptyList()

/** The genre ids each scope offers; a scope that did not say is missing. */
typealias ScopeGenres = Map<SearchScope, List<Int>>

fun scopesOf(type: ContentFilter): List<SearchScope> = when (type) {
    ContentFilter.ALL -> SearchScope.entries
    ContentFilter.MOVIES -> listOf(SearchScope.MOVIES)
    ContentFilter.SERIES -> listOf(SearchScope.SERIES)
    ContentFilter.ANIME -> listOf(SearchScope.ANIME)
}

/** The genres the menu offers for a type: any scope has them. */
fun genresFor(type: ContentFilter, known: ScopeGenres): List<Int> =
    scopesOf(type).flatMap { known[it].orEmpty() }.distinct().sorted()

/** The scopes to ask: those of the type that offer every wanted genre; a scope whose genres are unknown is asked. */
fun scopesFor(filters: SearchFilters, known: ScopeGenres): List<SearchScope> = scopesOf(filters.type).filter { scope ->
    val offered = known[scope] ?: return@filter true
    offered.containsAll(filters.genres.with)
}

/** The question to one scope; an excluded genre it does not offer is left out, as none of its titles has it. */
fun scopeQuery(scope: SearchScope, filters: SearchFilters, known: ScopeGenres, page: Int): TvDiscoverFilterQueryV1 {
    val offered = known[scope]
    return TvDiscoverFilterQueryV1(
        scopeSlug = scope.slug, page = page, sortId = filters.order.takeIf { it != SearchOrder.POPULAR }?.sortId,
        genreIds = filters.genres.with.sorted(), yearFrom = filters.years.from, yearTo = filters.years.to,
        excludedGenreIds = filters.genres.without.filter { offered == null || it in offered }.sorted(),
        minimumRating = filters.minimumRating,
    )
}

/** From next year back to 1940, as the website lists them. */
fun searchYears(thisYear: Int): List<Int> = (thisYear + 1 downTo FIRST_YEAR).toList()

/** The scopes' pages take turns, each in its own order. */
fun interleave(parts: List<List<HomeCard>>): List<HomeCard> {
    val longest = parts.maxOfOrNull { it.size } ?: 0
    return buildList { for (i in 0 until longest) parts.forEach { part -> part.getOrNull(i)?.let(::add) } }
}

/** The viewer's own titles, then what the catalogs found; a title both know is shown once. */
fun withLibraryFirst(library: List<HomeCard>, outside: List<List<HomeCard>>): List<HomeCard> =
    (library + interleave(outside)).distinctBy { it.workId }

/** The part of the filter a card can answer by itself: years and rating. Cards name no genres. */
fun narrowed(cards: List<HomeCard>, filters: SearchFilters): List<HomeCard> =
    cards.filter { it.year in filters.years && meetsRating(it.rating, filters.minimumRating) }
