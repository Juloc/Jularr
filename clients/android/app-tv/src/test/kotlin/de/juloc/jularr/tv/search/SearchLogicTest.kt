package de.juloc.jularr.tv.search

import de.juloc.jularr.tv.TvContentFilter
import de.juloc.jularr.tv.home.HomeCard
import de.juloc.jularr.tv.home.HomeFormat
import de.juloc.jularr.tv.home.HomeTarget
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

internal fun searchCard(id: Long, title: String = "T$id", year: Int? = null, rating: Double? = null) = HomeCard(
    key = "search:$id", title = title, imageUrl = null, backdropUrl = null, overview = null, year = year, rating = rating,
    format = HomeFormat.MOVIE, inLibrary = false, target = HomeTarget.Work(id),
)

class SearchLogicTest {
    private val movies = SearchOptions(listOf(1, 3, 4), listOf("US", "DE"), listOf(2, 3, 6, 7))
    private val anime = SearchOptions(listOf(1, 5, 9), listOf("JP", "KR"), listOf(1, 2, 3, 4, 5, 6, 7))
    private val known = mapOf(SearchScope.MOVIES to movies, SearchScope.SERIES to movies, SearchScope.ANIME to anime)

    @Test fun allTypesOfferEveryGenreAndCountryButOnlyTheSortsAllShare() {
        val all = SearchLogic.options(TvContentFilter.ALL, known)
        assertEquals(listOf(1, 3, 4, 5, 9), all.genres)
        assertEquals(listOf("US", "DE", "JP", "KR"), all.countries)
        assertEquals(listOf(2, 3, 6, 7), all.sorts)
        assertEquals(listOf(2, 1, 3, 4, 5, 6, 7), SearchLogic.options(TvContentFilter.ANIME, known).sorts)
    }

    @Test fun popularityComesFirstInTheSortMenu() {
        assertEquals(listOf(2, 1, 3), SearchLogic.options(TvContentFilter.ANIME, mapOf(SearchScope.ANIME to SearchOptions(emptyList(), emptyList(), listOf(1, 2, 3)))).sorts)
    }

    @Test fun aChoiceTheNewTypeDoesNotOfferIsDropped() {
        val chosen = SearchFilters(type = TvContentFilter.MOVIES, genre = 9, country = "JP", sort = 4, year = 2020)
        val clamped = SearchLogic.clamp(chosen, SearchLogic.options(TvContentFilter.MOVIES, known))
        assertEquals(SearchFilters(type = TvContentFilter.MOVIES, genre = null, country = null, sort = null, year = 2020), clamped)
    }

    @Test fun withoutKnownOptionsNothingIsDropped() {
        val chosen = SearchFilters(genre = 9)
        assertEquals(chosen, SearchLogic.clamp(chosen, SearchOptions.None))
    }

    @Test fun ownTitlesComeFirstAndOnlyOnceUnlessASortSaysOtherwise() {
        val own = listOf(searchCard(2, year = 2001))
        val outside = listOf(listOf(searchCard(1, year = 2020), searchCard(2, year = 2001)), listOf(searchCard(3, year = 2010)))
        assertEquals(listOf(2L, 1L, 3L), SearchLogic.withLibraryFirst(own, outside, SortId.POPULARITY).map { (it.target as HomeTarget.Work).workId })
        assertEquals(listOf(1L, 3L, 2L), SearchLogic.withLibraryFirst(own, outside, SortId.RELEASED).map { (it.target as HomeTarget.Work).workId })
    }

    @Test fun onlyScopesThatOfferTheChoiceAreAsked() {
        assertEquals(listOf(SearchScope.ANIME), SearchLogic.scopesFor(SearchFilters(genre = 9), known))
        assertEquals(listOf(SearchScope.MOVIES, SearchScope.SERIES), SearchLogic.scopesFor(SearchFilters(country = "US"), known))
        assertEquals(SearchScope.entries, SearchLogic.scopesFor(SearchFilters(), known))
        assertEquals(SearchScope.entries, SearchLogic.scopesFor(SearchFilters(genre = 9), emptyMap()))
    }

    @Test fun yearsRunFromNextYearBackTo1940() {
        val years = SearchLogic.years(2026)
        assertEquals(2027, years.first())
        assertEquals(1940, years.last())
    }

    @Test fun scopesTakeTurnsWhenTheOrderIsTheServers() {
        val merged = SearchLogic.merge(listOf(listOf(searchCard(1), searchCard(2), searchCard(3)), listOf(searchCard(10), searchCard(11))), SortId.POPULARITY)
        assertEquals(listOf(1L, 10L, 2L, 11L, 3L), merged.map { (it.target as HomeTarget.Work).workId })
    }

    @Test fun aSortTheCardsCarryDataForOrdersTheJoinedPage() {
        val a = listOf(searchCard(1, "b", 2001, 5.0), searchCard(2, "d", 1999, null))
        val b = listOf(searchCard(3, "A", 2020, 8.0))
        assertEquals(listOf(3L, 1L, 2L), ids(SearchLogic.merge(listOf(a, b), SortId.SCORE)))
        assertEquals(listOf(3L, 1L, 2L), ids(SearchLogic.merge(listOf(a, b), SortId.RELEASED)))
        assertEquals(listOf(3L, 1L, 2L), ids(SearchLogic.merge(listOf(a, b), SortId.TITLE)))
    }

    @Test fun oneListKeepsTheServersOrderForServerOnlySorts() {
        val one = listOf(searchCard(2, year = 1990), searchCard(1, year = 2020))
        assertEquals(listOf(2L, 1L), ids(SearchLogic.merge(listOf(one), SortId.TRENDING)))
    }

    @Test fun theYearNarrowsWhatTheCardsSay() {
        val cards = listOf(searchCard(1, year = 2020), searchCard(2, year = 2019), searchCard(3, year = null))
        assertEquals(listOf(1L), ids(SearchLogic.inYear(cards, 2020)))
        assertEquals(3, SearchLogic.inYear(cards, null).size)
    }

    @Test fun resetClearsTypeAndFiltersButKeepsTheSort() {
        val f = SearchFilters(TvContentFilter.ANIME, 1, 2020, "JP", SortId.SCORE)
        assertTrue(f.narrowed)
        assertEquals(SearchFilters(sort = SortId.SCORE), f.cleared())
        assertTrue(!f.cleared().narrowed)
    }

    private fun ids(cards: List<HomeCard>) = cards.map { (it.target as HomeTarget.Work).workId }
}
