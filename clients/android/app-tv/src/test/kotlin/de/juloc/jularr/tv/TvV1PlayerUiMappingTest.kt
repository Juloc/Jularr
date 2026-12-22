package de.juloc.jularr.tv

import de.juloc.jularr.core.api.playbackextras.TvV1PlaybackMarker
import de.juloc.jularr.core.api.playbackextras.TvV1PlaybackPreferences
import org.junit.Assert.*
import org.junit.Test
import java.math.BigDecimal

class TvV1PlayerUiMappingTest {
    private val preferences = TvV1PlaybackPreferences(
        audioLanguage = null, subtitleLanguage = null, subtitleModeTypeId = 2,
        speed = BigDecimal("1.00"), autoplayNext = true, introSkipModeTypeId = 3,
        outroSkipModeTypeId = 1, autoplayPreviews = true, profileLanguage = "de", deviceQuality = 1,
    )

    @Test fun onlyAllowedRealServerMarkersBecomeSkipControls() {
        val markers = listOf(TvV1PlaybackMarker(1, 500, 4000), TvV1PlaybackMarker(2, 50000, 58000))
        val segments = TvV1PlayerUiMapping.skipSegments(markers, preferences)
        assertEquals("intro", segments[0].kind)
        assertTrue(segments[0].canSkip)
        assertEquals(4000L, TvV1PlayerUiMapping.automaticSkipTarget(1000, markers, preferences))
        assertFalse(segments[1].canSkip)
        assertNull(TvV1PlayerUiMapping.automaticSkipTarget(55000, markers, preferences))
    }
}
