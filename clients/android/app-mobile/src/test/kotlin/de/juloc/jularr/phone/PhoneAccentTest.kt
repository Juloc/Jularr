package de.juloc.jularr.phone

import de.juloc.jularr.phone.ui.Accents
import de.juloc.jularr.phone.ui.PhoneAccent
import de.juloc.jularr.phone.ui.ThemeMode
import de.juloc.jularr.phone.ui.lookOf
import de.juloc.jularr.phone.ui.phoneColors
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class PhoneAccentTest {
    @Test
    fun textOnEveryAccentIsReadableInBothLooks() {
        for (light in listOf(false, true)) {
            for (accent in Accents) {
                val colors = phoneColors(light, accent)
                assertTrue("$accent light=$light", PhoneAccent.contrast(colors.accent, colors.onAccent) >= PhoneAccent.READABLE)
            }
        }
    }

    @Test
    fun anUnknownStoredLookFallsBackToTheDefault() {
        assertEquals(ThemeMode.DARK, lookOf("x", "#000000").mode)
        assertEquals(Accents.first(), lookOf("x", "#000000").accent)
        assertEquals(ThemeMode.PHONE, lookOf("PHONE", null).mode)
    }
}
