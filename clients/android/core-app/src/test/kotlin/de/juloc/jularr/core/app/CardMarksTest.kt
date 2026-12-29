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
    fun everyThreeLetterCodeOfAFileBecomesTheTwoLetterCode() {
        val expected = mapOf(
            "ind" to "id", "may" to "ms", "msa" to "ms", "gre" to "el", "ell" to "el", "rum" to "ro", "ron" to "ro", "jpn" to "ja",
            "ger" to "de", "deu" to "de", "heb" to "he", "yid" to "yi", "tha" to "th", "vie" to "vi", "hrv" to "hr", "srp" to "sr",
            "alb" to "sq", "arm" to "hy", "baq" to "eu", "bur" to "my", "chi" to "zh", "cze" to "cs", "dut" to "nl", "fre" to "fr",
            "geo" to "ka", "ice" to "is", "mac" to "mk", "mao" to "mi", "per" to "fa", "slo" to "sk", "tib" to "bo", "wel" to "cy",
        )
        assertEquals(expected, expected.mapValues { LanguageCode.of(it.key) })
    }

    @Test
    fun olderCodesAndRegionsAreReadAndAnUnknownCodeStays() {
        assertEquals("id", LanguageCode.of("in"))
        assertEquals("he", LanguageCode.of("iw-IL"))
        assertEquals("pt", LanguageCode.of("pt-BR"))
        assertEquals("pt", LanguageCode.of("por-BR"))
        assertEquals("zz", LanguageCode.of("zz"))
        assertEquals("qqq", LanguageCode.of("qqq"))
        assertEquals("commentary", LanguageCode.of("Commentary"))
        assertEquals("", LanguageCode.of(" "))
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
