package de.juloc.jularr.core.app

import de.juloc.jularr.core.app.media.CardMark
import de.juloc.jularr.core.app.media.ContentFilter
import de.juloc.jularr.core.app.media.LanguageCode
import de.juloc.jularr.core.app.media.Languages
import de.juloc.jularr.core.app.media.cardMark
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class CardMarksTest {
    private val german = Languages("de", "de")

    @Test
    fun aTitleNotInTheLibraryGetsTheDownloadArrow() {
        assertEquals(CardMark.Download, cardMark(false, listOf("de"), emptyList(), german))
        assertEquals(CardMark.Download, cardMark(false, emptyList(), emptyList(), null))
    }

    @Test
    fun audioWinsOverSubtitles() {
        assertEquals(CardMark.Audio("de"), cardMark(true, listOf("ja", "ger"), listOf("de"), german))
        assertEquals(CardMark.Subtitles("de"), cardMark(true, listOf("ja"), listOf("de"), german))
    }

    @Test
    fun otherOrUnknownLanguagesGiveNoMark() {
        assertEquals(CardMark.None, cardMark(true, listOf("ja"), listOf("en"), german))
        assertEquals(CardMark.None, cardMark(true, listOf("de"), emptyList(), null))
    }

    @Test
    fun languageCodesAreReadLikeTheWebsiteReadsThem() {
        assertEquals("ja", LanguageCode.of("JPN"))
        assertEquals("de", LanguageCode.of("de-DE"))
        assertEquals("pt", LanguageCode.of("pt_BR"))
        assertEquals(Languages("ja", "de"), Languages.of("jpn", "off", "de"))
    }

    @Test
    fun theContentFilterTellsMoviesFromSeriesAndAnime() {
        assertTrue(ContentFilter.MOVIES.includes("ANIME_MOVIE"))
        assertFalse(ContentFilter.SERIES.includes("movie"))
        assertTrue(ContentFilter.ANIME.includes("TV"))
        assertFalse(ContentFilter.ANIME.includes("MOVIE"))
        assertTrue(ContentFilter.ALL.includes(null))
    }
}
