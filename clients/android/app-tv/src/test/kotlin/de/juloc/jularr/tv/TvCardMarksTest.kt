package de.juloc.jularr.tv

import org.junit.Assert.assertEquals
import org.junit.Test

class TvCardMarksTest {
    private val german = TvLanguages("de", "de")

    @Test
    fun aTitleNotInTheLibraryGetsTheDownloadArrow() {
        assertEquals(TvCardMark.Download, tvCardMark(false, listOf("de"), emptyList(), german))
        assertEquals(TvCardMark.Download, tvCardMark(false, emptyList(), emptyList(), null))
    }

    @Test
    fun audioInTheWantedLanguageWins() {
        assertEquals(TvCardMark.Audio("de"), tvCardMark(true, listOf("ja", "ger"), listOf("de"), german))
    }

    @Test
    fun onlySubtitlesInTheWantedLanguageGiveTheSubtitleMark() {
        assertEquals(TvCardMark.Subtitles("de"), tvCardMark(true, listOf("ja"), listOf("de"), german))
    }

    @Test
    fun otherOrUnknownLanguagesGiveNoMark() {
        assertEquals(TvCardMark.None, tvCardMark(true, listOf("ja"), listOf("en"), german))
        assertEquals(TvCardMark.None, tvCardMark(true, emptyList(), emptyList(), german))
        assertEquals(TvCardMark.None, tvCardMark(true, listOf("de"), emptyList(), null))
    }

    @Test
    fun audioAndSubtitlesHaveTheirOwnWantedLanguage() {
        val mixed = TvLanguages("ja", "de")
        assertEquals(TvCardMark.Audio("ja"), tvCardMark(true, listOf("jpn"), listOf("de"), mixed))
        assertEquals(TvCardMark.Subtitles("de"), tvCardMark(true, listOf("en"), listOf("de"), mixed))
    }

    @Test
    fun languageCodesAreReadLikeTheWebsiteReadsThem() {
        assertEquals("ja", TvLanguage.code("JPN"))
        assertEquals("de", TvLanguage.code("de-DE"))
        assertEquals("pt", TvLanguage.code("pt_BR"))
        assertEquals("en", TvLanguage.code(" en "))
    }

    @Test
    fun theProfileLanguageFillsWhatIsNotSet() {
        assertEquals(TvLanguages("de", "de"), TvLanguages.of(null, null, "de-DE"))
        assertEquals(TvLanguages("ja", "de"), TvLanguages.of("jpn", "off", "de"))
        assertEquals(TvLanguages("en", "fr"), TvLanguages.of("en", "fr", "de"))
        assertEquals(TvLanguages("de", "de"), TvLanguages.of("", "  ", "de"))
    }
}
