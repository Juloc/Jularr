package de.juloc.jularr.tv.home

import de.juloc.jularr.tv.TvContentFilter
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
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
        val rows = HomeRows.build(data, TvContentFilter.ALL, libraryOnly = false)
        assertEquals(listOf("v1-continue", "discover:movies:1", "recent", "series", "movies"), rows.map { it.key })
        assertEquals(HomeTitle.Server("Weiterschauen"), rows.first().title)
        assertEquals(HomeRowStyle.WIDE, rows.first().style)
        assertEquals(listOf(true, true), rows.drop(3).map { it.paged })
        assertEquals(listOf(1L, 3L), rows.first { it.key == "series" }.cards.map { (it.target as HomeTarget.Work).workId })
    }

    @Test
    fun withoutServerRowsTheAppKeepsItsShelvesAndAddsSeriesAndMovies() {
        val rows = HomeRows.build(data.copy(layout = HomeLayout.DefaultShelves), TvContentFilter.ALL, libraryOnly = false)
        assertEquals(listOf("v1-continue", "recent", "discover:movies:1", "series", "movies"), rows.map { it.key })
        assertEquals(HomeTitle.Known(HomeTitle.Known.Kind.CONTINUE), rows.first().title)
        assertEquals(HomeTitle.Feed(1, HomeFormat.MOVIE), rows[2].title)
    }

    @Test
    fun aHiddenContinueShelfAndNoDiscoverLeaveOnlyTheRest() {
        val rows = HomeRows.build(data.copy(layout = HomeLayout.Shelves(listOf(4))), TvContentFilter.ALL, libraryOnly = false)
        assertEquals(listOf("recent", "series", "movies"), rows.map { it.key })
    }

    @Test
    fun nothingShowsBeforeTheLayoutIsKnown() {
        assertTrue(HomeRows.build(data.copy(layout = null), TvContentFilter.ALL, libraryOnly = false).isEmpty())
    }

    @Test
    fun anUnknownKindIsSkippedAndEmptyRowsAreDropped() {
        val layout = HomeLayout.Server(listOf(HomeServerRow("podcasts", "X", null, null), HomeServerRow("discover", "Y", "books", 2)))
        assertTrue(HomeRows.build(data.copy(layout = layout), TvContentFilter.ALL, libraryOnly = false).isEmpty())
    }

    @Test
    fun theMovieFilterAlsoFiltersContinueWatching() {
        val rows = HomeRows.build(data, TvContentFilter.MOVIES, libraryOnly = false)
        assertEquals(listOf("v1continue:11"), rows.first { it.key == "v1-continue" }.cards.map { it.key })
        assertEquals(listOf("anime:2", "anime:4"), rows.first { it.key == "movies" }.cards.map { it.key })
        assertTrue(rows.none { it.key == "series" })
    }

    @Test
    fun theSeriesAndAnimeFiltersKeepAnimeWhereTheOldFilterDid() {
        val series = HomeRows.build(data, TvContentFilter.SERIES, libraryOnly = false)
        assertEquals(listOf("v1continue:10", "v1continue:12"), series.first { it.key == "v1-continue" }.cards.map { it.key })
        assertTrue(series.none { it.key == "discover:movies:1" })
        val anime = HomeRows.build(data, TvContentFilter.ANIME, libraryOnly = false)
        assertEquals(listOf("v1continue:12"), anime.first { it.key == "v1-continue" }.cards.map { it.key })
        assertEquals(listOf("anime:3", "anime:4"), anime.first { it.key == "recent" }.cards.map { it.key })
    }

    @Test
    fun recentlyAddedShowsTheFirstTwentyOfWhatTheFilterKeeps() {
        val library = (1L..30L).map { cardOf(it, HomeFormat.SERIES) }
        val rows = HomeRows.build(HomeData(serverLayout, library = library), TvContentFilter.ALL, libraryOnly = false)
        assertEquals(20, rows.first { it.key == "recent" }.cards.size)
        assertEquals(30, rows.first { it.key == "series" }.cards.size)
    }

    private val trendingMovies = feedOf("movies", 1, HomeFormat.MOVIE, 1, 2, 3, 4, 5, 6)
    private val trendingSeries = feedOf("series", 1, HomeFormat.SERIES, 11, 12, 13, 14, 15, 16)
    private val withTrending = data.copy(feeds = listOf(trendingMovies, trendingSeries))

    @Test
    fun topTenMixesFilmsAndSeriesInTurnAndComesAfterContinueWatching() {
        val rows = HomeRows.build(withTrending, TvContentFilter.ALL, libraryOnly = false)
        assertEquals(listOf("v1-continue", "top-ten"), rows.take(2).map { it.key })
        val top = rows[1]
        assertEquals(HomeRowStyle.TOP_TEN, top.style)
        assertEquals(listOf(1L, 11L, 2L, 12L, 3L, 13L, 4L, 14L, 5L, 15L), top.cards.map { (it.target as HomeTarget.Work).workId })
    }

    @Test
    fun topTenOfOneTypeFollowsTheFilterAndFewerThanFiveGiveNoRow() {
        val movies = HomeRows.build(withTrending, TvContentFilter.MOVIES, libraryOnly = false).first { it.key == "top-ten" }
        assertEquals(6, movies.cards.size)
        assertTrue(HomeRows.build(data, TvContentFilter.ALL, libraryOnly = false).none { it.key == "top-ten" })
    }

    @Test
    fun topTenHasNoDoubles() {
        val same = feedOf("series", 1, HomeFormat.SERIES, 1, 2, 3, 4, 5, 6)
        val rows = HomeRows.build(data.copy(feeds = listOf(trendingMovies, same)), TvContentFilter.ALL, libraryOnly = false)
        val ids = rows.first { it.key == "top-ten" }.cards.map { (it.target as HomeTarget.Work).workId }
        assertEquals(ids.distinct(), ids)
        assertEquals(6, ids.size)
    }

    @Test
    fun forYouMixesTheShelvesInTurnWithTitlesInAndOutOfTheLibraryWithoutDoubles() {
        val taste = listOf(tasteOf("movies", HomeFormat.MOVIE, 1, 2, 3), tasteOf("series", HomeFormat.SERIES, 2, 21))
        val row = HomeRows.build(data.copy(taste = taste), TvContentFilter.ALL, libraryOnly = false).first { it.key == "for-you" }
        assertEquals(listOf(1L, 2L, 21L, 3L), row.cards.map { (it.target as HomeTarget.Work).workId })
        assertEquals(HomeTitle.Known(HomeTitle.Known.Kind.FOR_YOU), row.title)
    }

    @Test
    fun forYouComesAfterTopTenAndBeforeTheServersRows() {
        val full = withTrending.copy(taste = listOf(tasteOf("movies", HomeFormat.MOVIE, 1, 2)))
        assertEquals(
            listOf("v1-continue", "top-ten", "for-you", "discover:movies:1", "recent", "series", "movies"),
            HomeRows.build(full, TvContentFilter.ALL, libraryOnly = false).map { it.key },
        )
    }

    @Test
    fun onlyMyLibraryKeepsTitlesInTheLibraryAndDropsEmptyRows() {
        val taste = listOf(tasteOf("movies", HomeFormat.MOVIE, 1, 3), tasteOf("series", HomeFormat.SERIES, 2))
        val rows = HomeRows.build(data.copy(taste = taste, feeds = listOf(feedOf("movies", 1, HomeFormat.MOVIE, 1, 3))), TvContentFilter.ALL, libraryOnly = true)
        assertEquals(listOf(2L), rows.first { it.key == "for-you" }.cards.map { (it.target as HomeTarget.Work).workId })
        assertTrue(rows.none { it.key == "discover:movies:1" })
    }

    @Test
    fun bothFiltersCombine() {
        val taste = listOf(tasteOf("movies", HomeFormat.MOVIE, 2, 4), tasteOf("series", HomeFormat.SERIES, 6))
        val rows = HomeRows.build(data.copy(taste = taste), TvContentFilter.MOVIES, libraryOnly = true)
        assertEquals(listOf(2L, 4L), rows.first { it.key == "for-you" }.cards.map { (it.target as HomeTarget.Work).workId })
    }

    @Test
    fun theHeroIsTheFirstForYouTitleInTheLibraryVariedByDayAmongTheFirstFive() {
        val cards = (1L..8L).map { cardOf(it, inLibrary = it != 1L) }
        val days = (0L..4L).map { HomeRows.pickHero(cards, emptyList(), it)!!.card.target }
        assertEquals((2L..6L).map { HomeTarget.Work(it) }, days)
        assertEquals(HomeHeroLabel.FOR_YOU_IN_LIBRARY, HomeRows.pickHero(cards, emptyList(), 0)!!.label)
        assertEquals(days[0], HomeRows.pickHero(cards, emptyList(), 5)!!.card.target)
    }

    @Test
    fun theHeroFallsBackToTheFirstForYouTitleThenToTrending() {
        val bare = cardOf(1, inLibrary = true).copy(overview = null)
        val missing = cardOf(2, inLibrary = false)
        assertEquals(HomeHero(bare, HomeHeroLabel.FOR_YOU), HomeRows.pickHero(listOf(bare, missing), listOf(cardOf(9)), 3))
        assertEquals(HomeHero(cardOf(9), HomeHeroLabel.TRENDING), HomeRows.pickHero(emptyList(), listOf(cardOf(9)), 3))
        assertNull(HomeRows.pickHero(emptyList(), emptyList(), 3))
    }

    @Test
    fun withoutAContinueShelfThereIsNoContinueRowButTopTenStays() {
        val rows = HomeRows.build(withTrending.copy(layout = HomeLayout.Shelves(listOf(4))), TvContentFilter.ALL, libraryOnly = false)
        assertEquals(listOf("top-ten", "recent", "series", "movies"), rows.map { it.key })
    }
}
