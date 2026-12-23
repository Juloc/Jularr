package de.juloc.jularr.core.app

import de.juloc.jularr.core.app.library.LibraryQuery
import de.juloc.jularr.core.app.library.LibrarySeen
import de.juloc.jularr.core.app.library.LibrarySort
import de.juloc.jularr.core.app.library.activeFilters
import de.juloc.jularr.core.app.media.ActiveFilter
import de.juloc.jularr.core.app.media.ContentFilter
import de.juloc.jularr.core.app.media.GenreChoice
import de.juloc.jularr.core.app.media.GenreFilter
import de.juloc.jularr.core.app.media.YearSpan
import de.juloc.jularr.core.app.media.meetsRating
import de.juloc.jularr.core.app.search.SearchFilters
import de.juloc.jularr.core.app.search.SearchOrder
import de.juloc.jularr.core.app.search.SearchScope
import de.juloc.jularr.core.app.search.activeFilters
import de.juloc.jularr.core.app.search.scopeQuery
import de.juloc.jularr.core.app.search.scopesFor
import de.juloc.jularr.core.app.search.searchOrders
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class FiltersTest {
    private val known = mapOf(
        SearchScope.MOVIES to listOf(1, 2, 3), SearchScope.SERIES to listOf(1, 2), SearchScope.ANIME to listOf(1, 3),
    )

    @Test
    fun aGenreTurnsFromAnyToWithToWithoutAndBack() {
        val with = GenreFilter<Int>().next(1)
        val without = with.next(1)
        assertEquals(GenreChoice.WITH, with.choice(1))
        assertEquals(GenreChoice.WITHOUT, without.choice(1))
        assertEquals(GenreFilter<Int>(), without.next(1))
    }

    @Test
    fun aSpanIsADecadeOrFree() {
        assertEquals(YearSpan(1990, 1999), YearSpan.decadeOf(1994))
        assertEquals(1990, YearSpan.decadeOf(1994).decade)
        assertNull(YearSpan(1990, 1998).decade)
        assertNull(YearSpan(1991, 2000).decade)
        assertEquals(2004, YearSpan.of(2004).single)
        assertTrue(2001 in YearSpan(from = 2000))
        assertFalse(1999 in YearSpan(from = 2000))
        assertFalse(null in YearSpan(to = 2000))
        assertTrue(null in YearSpan())
        assertFalse(meetsRating(null, 0.0))
        assertTrue(meetsRating(7.5, 7.5))
    }

    @Test
    fun eachActiveFilterRemovesItselfAndResetKeepsTheType() {
        val filters = SearchFilters(
            ContentFilter.MOVIES, GenreFilter(setOf(1), setOf(2)), YearSpan(2000, 2009), 7.0, SearchOrder.RATING,
        )
        val active = activeFilters(filters)
        assertEquals(
            listOf(
                ActiveFilter.With(1), ActiveFilter.Without(2), ActiveFilter.Years(YearSpan(2000, 2009)),
                ActiveFilter.MinimumRating(7.0),
            ),
            active.map { it.filter },
        )
        assertEquals(filters.copy(genres = GenreFilter(with = setOf(1))), active[1].removed)
        assertEquals(filters.copy(minimumRating = null), active[3].removed)
        assertEquals(SearchFilters(ContentFilter.MOVIES), filters.reset())
        assertTrue(activeFilters(filters.reset()).isEmpty())
    }

    @Test
    fun aScopeWithoutAWantedGenreIsNotAskedAndOneWithoutAnExcludedGenreIsAskedWithoutIt() {
        assertEquals(listOf(SearchScope.MOVIES, SearchScope.ANIME), scopesFor(SearchFilters(genres = GenreFilter(setOf(1, 3))), known))
        val without = SearchFilters(genres = GenreFilter(without = setOf(2, 3)), minimumRating = 8.0)
        assertEquals(SearchScope.entries, scopesFor(without, known))
        assertEquals(listOf(2, 3), scopeQuery(SearchScope.MOVIES, without, known, 1).excludedGenreIds)
        assertEquals(listOf(3), scopeQuery(SearchScope.ANIME, without, known, 1).excludedGenreIds)
        assertEquals(8.0, scopeQuery(SearchScope.ANIME, without, known, 1).minimumRating!!, 0.0)
        assertNull(scopeQuery(SearchScope.ANIME, without, known, 1).sortId)
        assertEquals(6, scopeQuery(SearchScope.ANIME, without.copy(order = SearchOrder.NEWEST), known, 1).sortId)
    }

    @Test
    fun onlyTheListWithoutATextHasOrders() {
        assertEquals(SearchOrder.entries, searchOrders(" "))
        assertTrue(searchOrders("dune").isEmpty())
    }

    @Test
    fun theLibraryAsksTheServerForEveryFilter() {
        val query = LibraryQuery(
            genres = GenreFilter(setOf("Drama"), setOf("Horror")), years = YearSpan(1990, 1999), minimumRating = 6.0,
            sort = LibrarySort.YEAR, seen = LibrarySeen.UNSEEN,
        )
        val filters = query.filters()
        assertEquals(listOf("Drama"), filters.genres)
        assertEquals(listOf("Horror"), filters.excludedGenres)
        assertEquals(1990 to 1999, filters.releaseYearFrom to filters.releaseYearTo)
        assertEquals(6.0, filters.minimumRating!!, 0.0)
        assertEquals(1, filters.progressStateId)
        val active = activeFilters(query)
        assertEquals(5, active.size)
        assertEquals(ActiveFilter.Seen(false), active.last().filter)
        assertEquals(LibrarySeen.ALL, active.last().removed.seen)
        assertEquals(LibraryQuery(), query.reset())
    }
}
