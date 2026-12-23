package de.juloc.jularr.core.app.player

import org.junit.Assert.assertEquals
import org.junit.Test

class JumpSecondsTest {
    @Test
    fun backTenAndForwardThirtyUnlessChosen() {
        assertEquals(JumpSeconds(10, 30), JumpSeconds.of(null, null, null))
        assertEquals(JumpSeconds(5, 60), JumpSeconds.of(5, 60, null))
        assertEquals(JumpSeconds(10, 30), JumpSeconds.of(7, 90, null))
    }

    @Test
    fun theOneNumberOfBeforeCountsForBothSides() {
        assertEquals(JumpSeconds(15, 15), JumpSeconds.of(null, null, 15))
        assertEquals(JumpSeconds(5, 15), JumpSeconds.of(5, null, 15))
    }

    @Test
    fun eachSideJumpsItsOwnStep() {
        val taps = PictureTaps { side -> if (side < 0) 10_000L else 30_000L }
        taps.tap(1, 0)
        assertEquals(PictureTap.Jump(1, 30_000), taps.tap(1, 100))
        taps.tap(-1, 5_000)
        assertEquals(PictureTap.Jump(-1, 10_000), taps.tap(-1, 5_100))
    }
}
