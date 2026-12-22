package de.juloc.jularr.tv.subtitles

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class SubtitlePlaceTest {
    @Test fun onlyWhatStandsLowCountsAsTheLowerText() {
        val sign = Span(50f, 120f)
        val upperLine = Span(800f, 860f)
        val lowerLine = Span(870f, 930f)
        assertEquals(800f, lowerTextTop(listOf(sign, lowerLine, upperLine), 1000f))
        assertNull(lowerTextTop(listOf(sign), 1000f))
    }

    @Test fun theSecondLineStandsAboveTheFirstAndNeverOverTheMiddle() {
        val place = SecondLinePlace()
        assertEquals(40, place.of("a", base = 40, lowerTop = null, gap = 6, highest = 500))
        assertEquals(206, place.of("a", base = 40, lowerTop = 200, gap = 6, highest = 500))
        assertEquals(500, place.of("b", base = 40, lowerTop = 900, gap = 6, highest = 500))
    }

    @Test fun itKeepsTheHighestPlaceWhileItsTextStays() {
        val place = SecondLinePlace()
        place.of("a", base = 40, lowerTop = 200, gap = 6, highest = 500)
        assertEquals(206, place.of("a", base = 40, lowerTop = 100, gap = 6, highest = 500))
        assertEquals(206, place.of("a", base = 40, lowerTop = null, gap = 6, highest = 500))
        assertEquals(106, place.of("b", base = 40, lowerTop = 100, gap = 6, highest = 500))
    }
}
