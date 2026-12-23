package de.juloc.jularr.core.app.player

import de.juloc.jularr.core.api.AppApiException
import kotlinx.coroutines.runBlocking
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class PlaybackFallbackTest {
    @Test
    fun aDecoderErrorIsConvertedOnce() {
        val failure = PlaybackFailure(4003, "video/hevc")
        assertEquals(FallbackStep.RetryWithout("hevc"), PlaybackFallback.decide(failure, alreadyRetried = false))
        assertEquals(FallbackStep.ShowError, PlaybackFallback.decide(failure, alreadyRetried = true))
    }

    @Test
    fun conversionTargetsAndOtherErrorsShowTheError() {
        assertEquals(FallbackStep.ShowError, PlaybackFallback.decide(PlaybackFailure(4003, "video/avc"), false))
        assertEquals(FallbackStep.ShowError, PlaybackFallback.decide(PlaybackFailure(2001, "video/hevc"), false))
        assertEquals(FallbackStep.ShowError, PlaybackFallback.decide(PlaybackFailure(4003, null), false))
    }

    @Test
    fun aCodecIsOnlyBrokenAfterThreeFiles() {
        assertEquals(setOf("hevc"), PlaybackFallback.excluded(mapOf("hevc" to setOf(5L)), 5L))
        assertTrue(PlaybackFallback.excluded(mapOf("hevc" to setOf(5L, 6L)), 9L).isEmpty())
        assertEquals(setOf("hevc"), PlaybackFallback.excluded(mapOf("hevc" to setOf(5L, 6L, 7L)), 9L))
    }

    @Test
    fun theStoredListIsForOneAppVersion() {
        val remembered = mapOf("hevc" to setOf(1L, 2L))
        val text = PlaybackFallback.format(remembered, 7)
        assertEquals(remembered, PlaybackFallback.parse(text, 7))
        assertTrue(PlaybackFallback.parse(text, 8).isEmpty())
    }

    @Test
    fun onlyAWakingStorageIsAskedAgain() = runBlocking {
        var calls = 0
        val waits = mutableListOf<Int>()
        val result = retryWhileStorageWaking(
            start = { if (++calls < 3) throw AppApiException(503, "storage_waking", "", null, "") else "ok" },
            onWaiting = { attempt, _ -> waits += attempt },
            wait = {},
        )
        assertEquals("ok", result)
        assertEquals(listOf(1, 2), waits)
        var other = 0
        runCatching { retryWhileStorageWaking<Unit>({ other++; throw AppApiException(503, "storage_unavailable", "", null, "") }, wait = {}) }
        assertEquals(1, other)
    }
}
