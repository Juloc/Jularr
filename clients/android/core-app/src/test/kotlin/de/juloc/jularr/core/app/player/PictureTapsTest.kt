package de.juloc.jularr.core.app.player

import org.junit.Assert.assertEquals
import org.junit.Test

class PictureTapsTest {
    private val taps = PictureTaps()

    @Test
    fun theFirstTapTogglesAndTheSecondJumps() {
        assertEquals(PictureTap.Toggle, taps.tap(1, 1_000))
        assertEquals(PictureTap.Jump(1, 10_000), taps.tap(1, 1_200))
        // Further taps of the run jump on.
        assertEquals(PictureTap.Jump(1, 20_000), taps.tap(1, 1_700))
    }

    @Test
    fun aLateOrOtherSideTapOnlyToggles() {
        assertEquals(PictureTap.Toggle, taps.tap(1, 1_000))
        assertEquals(PictureTap.Toggle, taps.tap(1, 1_500))
        assertEquals(PictureTap.Toggle, taps.tap(-1, 1_600))
    }

    @Test
    fun theMiddleNeverJumpsAndEndsARun() {
        assertEquals(PictureTap.Toggle, taps.tap(0, 1_000))
        assertEquals(PictureTap.Toggle, taps.tap(0, 1_100))
        taps.tap(1, 2_000)
        taps.tap(1, 2_100)
        assertEquals(PictureTap.Toggle, taps.tap(0, 2_200))
        assertEquals(PictureTap.Toggle, taps.tap(1, 2_300))
    }

    @Test
    fun theOuterThirdsAreTheSides() {
        assertEquals(-1, Gestures.tapSide(10f, 900f))
        assertEquals(0, Gestures.tapSide(450f, 900f))
        assertEquals(1, Gestures.tapSide(890f, 900f))
    }
}
