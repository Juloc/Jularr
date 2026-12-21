package de.juloc.jularr.tv.home

import de.juloc.jularr.tv.TvCardMark
import de.juloc.jularr.tv.TvLanguages
import org.junit.Assert.assertEquals
import org.junit.Test

class HomeMarksTest {
    private val german = TvLanguages("de", "de")
    private val library = listOf(
        cardOf(1).copy(audioLanguages = listOf("de")),
        cardOf(2).copy(subtitleLanguages = listOf("de")),
        cardOf(3).copy(audioLanguages = listOf("ja")),
    )

    private fun marks(cards: List<HomeCard>) = cards.map { it.mark }

    @Test
    fun libraryCardsAreMarkedByTheirOwnLanguages() {
        val marked = HomeData(library = library, languages = german).withMarks()
        assertEquals(listOf(TvCardMark.Audio("de"), TvCardMark.Subtitles("de"), TvCardMark.None), marks(marked.library))
    }

    @Test
    fun aDiscoverCardTakesItsLanguagesFromTheKnownLibraryCard() {
        val feed = HomeFeed("f", "movies", 1, HomeFormat.MOVIE, listOf(cardOf(1), cardOf(5, inLibrary = false), cardOf(4)))
        val marked = HomeData(library = library, feeds = listOf(feed), languages = german).withMarks()
        assertEquals(listOf(TvCardMark.Audio("de"), TvCardMark.Download, TvCardMark.None), marks(marked.feeds.single().cards))
    }

    @Test
    fun withoutAKnownPreferenceOnlyTheDownloadArrowShows() {
        val marked = HomeData(library = library + cardOf(9, inLibrary = false)).withMarks()
        assertEquals(listOf(TvCardMark.None, TvCardMark.None, TvCardMark.None, TvCardMark.Download), marks(marked.library))
    }

    @Test
    fun aContinueCardIsLookedUpByItsWork() {
        val resume = continueCardOf(0).copy(target = HomeTarget.Resume(1, 77, "E1"))
        val marked = HomeData(library = library, continueItems = listOf(resume), languages = german).withMarks()
        assertEquals(TvCardMark.Audio("de"), marked.continueItems.single().mark)
    }
}
