package de.juloc.jularr.core.app.search

import de.juloc.jularr.core.app.home.HomeCard
import de.juloc.jularr.core.app.media.ContentFilter
import de.juloc.jularr.core.app.media.TitleFormat

private const val FIRST_YEAR = 1940

/** The three Discover scopes Search reads, named as the server names them. */
enum class SearchScope(val slug: String, val format: TitleFormat) {
    MOVIES("movies", TitleFormat.MOVIE),
    SERIES("series", TitleFormat.SERIES),
    ANIME("anime", TitleFormat.ANIME),
}

data class SearchFilters(val type: ContentFilter = ContentFilter.ALL, val genre: Int? = null, val year: Int? = null)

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

/** The scopes to ask: those of the type that offer the chosen genre; a scope whose genres are unknown is asked. */
fun scopesFor(filters: SearchFilters, known: ScopeGenres): List<SearchScope> = scopesOf(filters.type).filter { scope ->
    val offered = known[scope] ?: return@filter true
    filters.genre == null || filters.genre in offered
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

fun inYear(cards: List<HomeCard>, year: Int?): List<HomeCard> =
    if (year == null) cards else cards.filter { it.year == year }
