package de.juloc.jularr.tv

import androidx.compose.ui.graphics.Color
import de.juloc.jularr.tv.settings.Accents
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class TvAccentTest {
    @Test
    fun textOnEveryAccentIsReadableInBothModes() {
        for (hex in Accents) for (light in listOf(false, true)) {
            val fill = TvAccent.of(hex, light)
            val contrast = TvAccent.contrast(fill, TvAccent.contentOn(fill))
            assertTrue("$hex light=$light has only $contrast", contrast >= TvAccent.READABLE)
        }
    }

    @Test
    fun theDefaultAccentIsLightOnDarkAndDarkOnLight() {
        assertEquals(Color(0xFFF1F1F4), TvAccent.of(Accents.first(), light = false))
        assertEquals(TvPalette.OnLight, TvAccent.of(Accents.first(), light = true))
    }

    @Test
    fun focusStandsOutFromTheLightPage() {
        for (hex in Accents) {
            val contrast = TvAccent.contrast(TvAccent.of(hex, light = true), TvPalette.LightBackground)
            assertTrue("$hex has only $contrast on the light page", contrast >= 1.7f)
        }
    }
}
