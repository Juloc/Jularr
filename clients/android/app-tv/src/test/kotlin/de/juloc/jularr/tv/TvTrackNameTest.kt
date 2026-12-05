package de.juloc.jularr.tv

import de.juloc.jularr.core.model.MediaTrack
import java.util.Locale
import org.junit.Assert.assertEquals
import org.junit.Test

class TvTrackNameTest {
    private fun track(title: String?, language: String?) = MediaTrack("t1", 1, "audio", null, language, title, false, false, false)

    @Test fun titleWinsThenLanguageNameThenId() {
        val saved = Locale.getDefault()
        Locale.setDefault(Locale.GERMAN)
        try {
            assertEquals("Deutsch 5.1", trackName(track("Deutsch 5.1", "de")))
            assertEquals("Japanisch", trackName(track(null, "ja")))
            assertEquals("Englisch", trackName(track(" ", "en")))
            assertEquals("t1", trackName(track(null, null)))
        } finally {
            Locale.setDefault(saved)
        }
    }
}
