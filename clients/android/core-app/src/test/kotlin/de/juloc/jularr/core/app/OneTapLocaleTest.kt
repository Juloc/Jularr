package de.juloc.jularr.core.app

import de.juloc.jularr.core.app.details.DetailsLocale
import de.juloc.jularr.core.app.details.oneTapLocale
import de.juloc.jularr.core.app.media.Languages
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class OneTapLocaleTest {
    private val german = DetailsLocale(1, "de-DE", "Deutsch")
    private val english = DetailsLocale(2, "en-US", "English")

    @Test
    fun aClearLanguageNeedsNoQuestion() {
        assertEquals(english, oneTapLocale(listOf(german, english), Languages("en", "en")))
        assertEquals(german, oneTapLocale(listOf(german), Languages("ja", "ja")))
    }

    @Test
    fun otherwiseTheViewerChooses() {
        assertNull(oneTapLocale(listOf(german, english), Languages("ja", "de")))
        assertNull(oneTapLocale(listOf(german, english), null))
        assertNull(oneTapLocale(emptyList(), Languages("de", "de")))
    }
}
