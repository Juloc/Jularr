package de.juloc.jularr.core.app

import de.juloc.jularr.core.app.texts.TextFormat
import org.junit.Assert.assertEquals
import org.junit.Test
import java.util.Locale

class TextFormatTest {
    private fun format(server: String, fallback: String, vararg args: Any) = TextFormat.format(server, fallback, args, Locale.GERMANY)

    @Test
    fun resourceNamesBecomeServerKeys() {
        assertEquals("mobile.connect_title", TextFormat.keyOf("mobile_connect_title"))
    }

    @Test
    fun serverPlaceholdersTakeTheFormatOfTheEnglishFallback() {
        assertEquals("S01 F07 · 40%", format("S{0} F{1} · {2}%", "S%1\$02d E%2\$02d · %3\$d%%", 1, 7, 40))
        assertEquals("Account 2", format("Account {0}", "Account %1\$d", 2))
    }

    @Test
    fun aMissingArgumentLeavesItsPlaceholder() {
        assertEquals("Weiter bei {0}", format("Weiter bei {0}", "Continue at %1\$s"))
    }

    @Test
    fun theServersLanguageTagBecomesTheAppsLocale() {
        assertEquals("BR", TextFormat.localeOf("pt-BR").country)
        assertEquals(Locale.getDefault(), TextFormat.localeOf(""))
        assertEquals(Locale.getDefault(), TextFormat.localeOf(null))
    }
}
