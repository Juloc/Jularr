package de.juloc.jularr.tv.home

import de.juloc.jularr.tv.TvContentFilter
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class HomeRowsTest {
    private val data = HomeData(
        layout = serverLayout,
        library = listOf(
            cardOf(1, HomeFormat.SERIES), cardOf(2, HomeFormat.MOVIE), cardOf(3, HomeFormat.ANIME), cardOf(4, HomeFormat.ANIME_MOVIE),
        ),
        continueItems = listOf(
            continueCardOf(10, HomeFormat.SERIES), continueCardOf(11, HomeFormat.MOVIE), continueCardOf(12, HomeFormat.ANIME),
        ),
        feeds = listOf(feedOf("movies", 1, HomeFormat.MOVIE, 100, 101)),
    )

    @Test
    fun serverRowsComeInTheServersOrderWithItsTitles() {
        val rows = HomeRows.build(data, TvContentFilter.ALL)
        assertEquals(listOf("v1-continue", "discover:movies:1", "recent", "series", "movies"), rows.map { it.key })
        assertEquals(HomeTitle.Server("Weiterschauen"), rows.first().title)
        assertTrue(rows.first().wide)
        assertEquals(listOf(true, true), rows.drop(3).map { it.paged })
        assertEquals(listOf(1L, 3L), rows.first { it.key == "series" }.cards.map { (it.target as HomeTarget.Work).workId })
    }

    @Test
    fun withoutServerRowsTheAppKeepsItsShelvesAndAddsSeriesAndMovies() {
        val rows = HomeRows.build(data.copy(layout = HomeLayout.DefaultShelves), TvContentFilter.ALL)
        assertEquals(listOf("v1-continue", "recent", "discover:movies:1", "series", "movies"), rows.map { it.key })
        assertEquals(HomeTitle.Known(HomeTitle.Known.Kind.CONTINUE), rows.first().title)
        assertEquals(HomeTitle.Feed(1, HomeFormat.MOVIE), rows[2].title)
    }

    @Test
    fun aHiddenContinueShelfAndNoDiscoverLeaveOnlyTheRest() {
        val rows = HomeRows.build(data.copy(layout = HomeLayout.Shelves(listOf(4))), TvContentFilter.ALL)
        assertEquals(listOf("recent", "series", "movies"), rows.map { it.key })
    }

    @Test
    fun nothingShowsBeforeTheLayoutIsKnown() {
        assertTrue(HomeRows.build(data.copy(layout = null), TvContentFilter.ALL).isEmpty())
    }

    @Test
    fun anUnknownKindIsSkippedAndEmptyRowsAreDropped() {
        val layout = HomeLayout.Server(listOf(HomeServerRow("podcasts", "X", null, null), HomeServerRow("discover", "Y", "books", 2)))
        assertTrue(HomeRows.build(data.copy(layout = layout), TvContentFilter.ALL).isEmpty())
    }

    @Test
    fun theMovieFilterAlsoFiltersContinueWatching() {
        val rows = HomeRows.build(data, TvContentFilter.MOVIES)
        assertEquals(listOf("v1continue:11"), rows.first { it.key == "v1-continue" }.cards.map { it.key })
        assertEquals(listOf("anime:2", "anime:4"), rows.first { it.key == "movies" }.cards.map { it.key })
        assertTrue(rows.none { it.key == "series" })
    }

    @Test
    fun theSeriesAndAnimeFiltersKeepAnimeWhereTheOldFilterDid() {
        val series = HomeRows.build(data, TvContentFilter.SERIES)
        assertEquals(listOf("v1continue:10", "v1continue:12"), series.first { it.key == "v1-continue" }.cards.map { it.key })
        assertTrue(series.none { it.key == "discover:movies:1" })
        val anime = HomeRows.build(data, TvContentFilter.ANIME)
        assertEquals(listOf("v1continue:12"), anime.first { it.key == "v1-continue" }.cards.map { it.key })
        assertEquals(listOf("anime:3", "anime:4"), anime.first { it.key == "recent" }.cards.map { it.key })
    }

    @Test
    fun recentlyAddedShowsTheFirstTwentyOfWhatTheFilterKeeps() {
        val library = (1L..30L).map { cardOf(it, HomeFormat.SERIES) }
        val rows = HomeRows.build(HomeData(serverLayout, library = library), TvContentFilter.ALL)
        assertEquals(20, rows.first { it.key == "recent" }.cards.size)
        assertEquals(30, rows.first { it.key == "series" }.cards.size)
    }
}
