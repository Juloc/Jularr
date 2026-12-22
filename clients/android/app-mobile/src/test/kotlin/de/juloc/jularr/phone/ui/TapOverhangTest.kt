package de.juloc.jularr.phone.ui

import org.junit.Assert.assertEquals
import org.junit.Test

class TapOverhangTest {
    @Test
    fun theTargetHangsDownAndOnlyTheRestReachesUp() {
        assertEquals(9, overhangAbove(visible = 25, tap = 48, below = 14))
        assertEquals(0, overhangAbove(visible = 43, tap = 48, below = 14))
        assertEquals(0, overhangAbove(visible = 60, tap = 60, below = 14))
    }
}
