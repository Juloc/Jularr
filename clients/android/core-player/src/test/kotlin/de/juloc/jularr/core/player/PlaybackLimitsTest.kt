package de.juloc.jularr.core.player

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class PlaybackLimitsTest {
    @Test fun theBufferIsAQuarterOfTheMemoryClassWithinItsLimits() {
        val mb = 1024 * 1024
        assertEquals(24 * mb, bufferTargetBytes(64))
        assertEquals(32 * mb, bufferTargetBytes(128))
        assertEquals(48 * mb, bufferTargetBytes(192))
        assertEquals(64 * mb, bufferTargetBytes(512))
    }

    @Test fun aLostConnectionIsRetriedWithGrowingPausesForAboutAMinute() {
        val pauses = (1..CONNECTION_RETRIES).map { connectionRetryDelayMs(it)!! }
        assertEquals(listOf(1_000L, 2_000L, 4_000L, 8_000L), pauses.take(4))
        assertTrue(pauses.sum() in 50_000L..70_000L)
        assertNull(connectionRetryDelayMs(CONNECTION_RETRIES + 1))
    }
}
