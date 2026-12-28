package de.juloc.jularr.core.app.player

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class HoldSpeedTest {
    private var speed = 1.25f
    private val hold = HoldSpeed({ speed }, { speed = it })

    @Test
    fun theFormerSpeedComesBack() {
        assertTrue(hold.start(playing = true))
        assertEquals(2f, speed, 0f)
        assertFalse(hold.start(playing = true))
        hold.end()
        hold.end()
        assertEquals(1.25f, speed, 0f)
    }

    @Test
    fun nothingHappensWhilePaused() {
        assertFalse(hold.start(playing = false))
        hold.end()
        assertEquals(1.25f, speed, 0f)
    }
}
