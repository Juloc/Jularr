package de.juloc.jularr.tv

import org.junit.Assert.assertEquals
import org.junit.Test

class TvTextFormatTest {
    @Test
    fun resourceNamesBecomeServerKeys() {
        assertEquals("tv.setup_title", TvTextFormat.keyOf("tv_setup_title"))
    }

    @Test
    fun serverPlaceholdersTakeTheFormatOfTheEnglishFallback() {
        // %1$02d pads the season, so the server text needs only {0}.
        assertEquals("S01 F07 · 40%", TvTextFormat.format("S{0} F{1} · {2}%", "S%1\$02d E%2\$02d · %3\$d%%", arrayOf(1, 7, 40)))
        assertEquals("Staffel 2 · Folge 3", TvTextFormat.format("Staffel {0} · Folge {1}", "Season %1\$d · Episode %2\$d", arrayOf(2, 3)))
    }

    @Test
    fun aMissingArgumentLeavesItsPlaceholder() {
        assertEquals("Weiter bei {0}", TvTextFormat.format("Weiter bei {0}", "Continue at %1\$s", emptyArray()))
    }

    @Test
    fun theServersLanguageTagBecomesTheAppsLocale() {
        assertEquals("Deutsch", TvTextFormat.localeOf("de").let { it.getDisplayLanguage(it) })
        assertEquals("BR", TvTextFormat.localeOf("pt-BR").country)
        assertEquals(java.util.Locale.getDefault(), TvTextFormat.localeOf(""))
        assertEquals(java.util.Locale.getDefault(), TvTextFormat.localeOf(null))
    }
}
