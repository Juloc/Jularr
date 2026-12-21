package de.juloc.jularr.tv.search

import de.juloc.jularr.tv.TvContentFilter
import de.juloc.jularr.tv.home.HomeCard

/** The pure rules of Search: which scopes answer, what the filter offers, how pages merge and sort. */
internal object SearchLogic {
    private const val FIRST_YEAR = 1940

    fun scopes(type: TvContentFilter): List<SearchScope> = when (type) {
        TvContentFilter.ALL -> SearchScope.entries
        TvContentFilter.MOVIES -> listOf(SearchScope.MOVIES)
        TvContentFilter.SERIES -> listOf(SearchScope.SERIES)
        TvContentFilter.ANIME -> listOf(SearchScope.ANIME)
    }

    /**
     * What the menus offer for a type. For all three types a genre or country is offered when any scope has it, a sort only when
     * every scope has it (the others could not be ordered the same way).
     */
    fun options(type: TvContentFilter, known: Map<SearchScope, SearchOptions>): SearchOptions {
        val parts = scopes(type).mapNotNull { known[it] }
        if (parts.isEmpty()) return SearchOptions.None
        val sorts = parts.map { it.sorts.toSet() }.reduce { a, b -> a intersect b }
        return SearchOptions(
            genres = parts.flatMap { it.genres }.distinct().sorted(),
            countries = parts.flatMap { it.countries }.distinct(),
            sorts = sorts.sortedBy { if (it == SortId.POPULARITY) 0 else it },
        )
    }

    /** Drops a choice the options no longer offer, for instance a genre only anime have after switching to films. */
    fun clamp(filters: SearchFilters, options: SearchOptions): SearchFilters {
        if (options == SearchOptions.None) return filters
        return filters.copy(
            genre = filters.genre?.takeIf { it in options.genres },
            country = filters.country?.takeIf { it in options.countries },
            sort = filters.sort?.takeIf { it in options.sorts },
        )
    }

    /** The scopes to ask: those of the type that offer every chosen filter; a scope whose options are unknown is asked. */
    fun scopesFor(filters: SearchFilters, known: Map<SearchScope, SearchOptions>): List<SearchScope> =
        scopes(filters.type).filter { scope ->
            val offered = known[scope] ?: return@filter true
            (filters.genre == null || filters.genre in offered.genres) &&
                (filters.country == null || filters.country in offered.countries) &&
                (filters.sort == null || filters.sort in offered.sorts)
        }

    /** The website lists every year from next year back to 1940. */
    fun years(thisYear: Int): List<Int> = (thisYear + 1 downTo FIRST_YEAR).toList()

    /**
     * Joins the pages of several scopes. A sort the cards carry the data for (score, release, title) orders the joined page; for the
     * others each scope's own order is kept and the scopes take turns.
     */
    fun merge(lists: List<List<HomeCard>>, sort: Int): List<HomeCard> {
        val parts = lists.filter { it.isNotEmpty() }
        if (parts.size <= 1) return sorted(parts.firstOrNull().orEmpty(), sort)
        val joined = if (comparator(sort) != null) parts.flatten() else interleave(parts)
        return sorted(joined, sort)
    }

    /** The viewer's own titles, then what the catalogs found; a title both know is shown once. A sort by card data orders them all. */
    fun withLibraryFirst(library: List<HomeCard>, outside: List<List<HomeCard>>, sort: Int): List<HomeCard> =
        sorted((library + merge(outside, sort)).distinctBy { it.target }, sort)

    /** Orders cards by data at hand; sorts the cards say nothing about keep the order they came in. */
    fun sorted(cards: List<HomeCard>, sort: Int): List<HomeCard> = comparator(sort)?.let { cards.sortedWith(it) } ?: cards

    fun inYear(cards: List<HomeCard>, year: Int?): List<HomeCard> = if (year == null) cards else cards.filter { it.year == year }

    private fun comparator(sort: Int): Comparator<HomeCard>? = when (sort) {
        SortId.SCORE -> compareByDescending<HomeCard> { it.rating ?: Double.NEGATIVE_INFINITY }
        SortId.RELEASED -> compareByDescending<HomeCard> { it.year ?: Int.MIN_VALUE }
        SortId.TITLE -> compareBy<HomeCard, String>(String.CASE_INSENSITIVE_ORDER) { it.title }
        else -> null
    }

    private fun interleave(parts: List<List<HomeCard>>): List<HomeCard> {
        val longest = parts.maxOf { it.size }
        return buildList { for (i in 0 until longest) parts.forEach { part -> part.getOrNull(i)?.let(::add) } }
    }
}
