package de.juloc.jularr.core.app

import de.juloc.jularr.core.api.catalog.TvWorkCardV1
import de.juloc.jularr.core.api.tvlegacy.TvV1CompletedByMediaType
import de.juloc.jularr.core.api.tvlegacy.TvV1ProfileStatistics
import de.juloc.jularr.core.app.grid.TitleGrid
import de.juloc.jularr.core.app.grid.TitlePage
import de.juloc.jularr.core.app.home.HomeCard
import de.juloc.jularr.core.app.home.libraryCard
import de.juloc.jularr.core.app.library.LibraryQuery
import de.juloc.jularr.core.app.library.LibrarySeen
import de.juloc.jularr.core.app.media.Answer
import de.juloc.jularr.core.app.media.ContentFilter
import de.juloc.jularr.core.app.media.LoadError
import de.juloc.jularr.core.app.search.Debounce
import de.juloc.jularr.core.app.search.RECENT_SEARCHES_LIMIT
import de.juloc.jularr.core.app.search.RecentSearches
import de.juloc.jularr.core.app.search.withLibraryFirst
import de.juloc.jularr.core.app.settings.watchNumbers
import de.juloc.jularr.core.app.storage.JsonFiles
import de.juloc.jularr.core.app.watchlist.WatchlistView
import de.juloc.jularr.core.app.watchlist.watchlistCard
import de.juloc.jularr.core.app.watchlist.watchlistShown
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.runBlocking
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.nio.file.Files

class PagesTest {
    private fun work(id: Long, units: Int = 0) = TvWorkCardV1(
        id, 1, null, "T$id", 2022, null, null, 1, true, 1, units, 1, emptyList(), emptyList(), 1, 0,
    )

    private fun card(id: Long): HomeCard = libraryCard(work(id))!!

    @Test
    fun filtersBecomeTheServersRequest() {
        val anime = LibraryQuery(ContentFilter.ANIME, seen = LibrarySeen.UNSEEN).nextGenre("Drama").filters()
        assertEquals(emptyList<Int>(), anime.mediaTypeIds)
        assertEquals(listOf(1), anime.mediaSubtypeIds)
        assertEquals(listOf("Drama"), anime.genres)
        assertEquals(1, anime.progressStateId)
        val all = LibraryQuery().filters()
        assertEquals(listOf(1, 2), all.mediaTypeIds)
        assertEquals(listOf(1), all.mediaSubtypeIds)
        assertNull(all.progressStateId)
        assertTrue(LibraryQuery().nextGenre("Drama").withType(ContentFilter.MOVIES).genres.isEmpty)
    }

    @Test
    fun pagesAddNoTitleTwiceAndAFailureKeepsTheCards() {
        var fail = false
        val grid = TitleGrid(CoroutineScope(Dispatchers.Unconfined)) { page ->
            if (fail) Answer.Failed(LoadError.Unreachable)
            else Answer.Ok(TitlePage(listOf(card(page.toLong()), card(page + 1L)), hasMore = page < 3))
        }
        grid.restart()
        grid.loadMore()
        assertEquals(listOf(1L, 2L, 3L), grid.state.value.cards.map { it.workId })
        fail = true
        grid.loadMore()
        assertEquals(3, grid.state.value.cards.size)
        assertEquals(LoadError.Unreachable, grid.state.value.error)
        fail = false
        grid.retry()
        assertEquals(listOf(1L, 2L, 3L, 4L), grid.state.value.cards.map { it.workId })
        assertEquals(false, grid.state.value.hasMore)
    }

    @Test
    fun watchlistViewsAndRemoval() {
        val cards = listOf(watchlistCard(work(1, units = 2))!!, watchlistCard(work(2))!!)
        val asked = listOf(card(9))
        fun ids(view: WatchlistView, remembered: Map<Long, Boolean> = emptyMap()) =
            watchlistShown(view, cards, asked, remembered).map { it.workId }
        assertEquals(listOf(1L, 2L), ids(WatchlistView.ALL))
        assertEquals(listOf(1L), ids(WatchlistView.HERE))
        assertEquals(listOf(2L), ids(WatchlistView.MISSING))
        assertEquals(listOf(9L), ids(WatchlistView.REQUESTED))
        assertEquals(listOf(2L), ids(WatchlistView.ALL, mapOf(1L to false)))
    }

    @Test
    fun onlyTheLatestTextIsAskedAfterThePause() = runBlocking {
        val asked = mutableListOf<String>()
        val debounce = Debounce(this, delayMs = 20) { asked += it }
        debounce.typed("dr")
        debounce.typed("dra")
        debounce.typed("drag")
        until { asked.isNotEmpty() }
        assertEquals(listOf("drag"), asked)
        debounce.typed("dragon")
        debounce.typed("")
        delay(80)
        assertEquals(listOf("drag", ""), asked)
        debounce.now("x")
        assertEquals("x", asked.last())
    }

    @Test
    fun theOwnTitlesStandFirstAndOnce() {
        val shown = withLibraryFirst(listOf(card(1)), listOf(listOf(card(2), card(1)), listOf(card(3))))
        assertEquals(listOf(1L, 2L, 3L), shown.map { it.workId })
    }

    @Test
    fun lastSearchesAreLimitedNewestFirstAndCanBeForgotten() {
        val directory = Files.createTempDirectory("searches").toFile()
        try {
            val recents = RecentSearches(JsonFiles(directory))
            (1..RECENT_SEARCHES_LIMIT + 3).forEach { recents.add("a", "q$it") }
            recents.add("a", "Q5")
            val kept = recents.read("a")
            assertEquals(RECENT_SEARCHES_LIMIT, kept.size)
            assertEquals("Q5", kept.first())
            assertTrue(kept.count { it.equals("q5", ignoreCase = true) } == 1)
            assertEquals(emptyList<String>(), recents.read("b"))
            recents.forget("a")
            assertEquals(emptyList<String>(), recents.read("a"))
        } finally {
            directory.deleteRecursively()
        }
    }

    @Test
    fun statisticsCountEpisodesAndFilms() {
        val numbers = watchNumbers(
            TvV1ProfileStatistics(
                26_400_000, 3, 0, listOf(TvV1CompletedByMediaType(2, 11), TvV1CompletedByMediaType(1, 2)), emptyList(),
            ),
        )
        assertEquals(7L to 20L, numbers.hours to numbers.minutes)
        assertEquals(11L to 2L, numbers.episodes to numbers.movies)
        assertTrue(watchNumbers(TvV1ProfileStatistics(0, 0, 0, emptyList(), emptyList())).isEmpty)
    }
}
