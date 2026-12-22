package de.juloc.jularr.tv.subtitles

import de.juloc.jularr.core.api.AppApiException
import de.juloc.jularr.core.api.playbackextras.TvV1SubtitlePart
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.awaitCancellation
import kotlinx.coroutines.cancelAndJoin
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withTimeout
import kotlinx.coroutines.yield
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.IOException
import java.net.SocketTimeoutException

class SubtitleRefreshTest {
    /** Time passes only in pauses, and the film plays along with it. */
    private var time = 0L
    private var position = 0L
    private var isPlaying = true
    private val pauses = mutableListOf<Long>()
    private val asked = mutableListOf<Pair<Long, Long>>()
    private val shown = mutableListOf<String>()
    private var running = 0
    private var mostRunning = 0

    private fun failure(status: Int) = AppApiException(status, "x", "x", null, "x")
    private fun part(name: String, untilMs: Long?): suspend () -> TvV1SubtitlePart<String> = { TvV1SubtitlePart(name, untilMs) }
    private fun fails(failure: Exception): suspend () -> TvV1SubtitlePart<String> = { throw failure }

    /** Each step answers one call; after the last one the call waits. */
    private fun drive(vararg steps: suspend () -> TvV1SubtitlePart<String>, onPause: () -> Unit = {}) = runBlocking {
        val open = ArrayDeque(steps.toList())
        val done = CompletableDeferred<Unit>()
        val refresh = SubtitleRefresh(
            load = { at ->
                asked += time to at
                mostRunning = maxOf(mostRunning, ++running)
                try {
                    yield()
                    val step = open.removeFirstOrNull() ?: run {
                        done.complete(Unit)
                        awaitCancellation()
                    }
                    step()
                } finally {
                    running--
                }
            },
            position = { position },
            now = { time },
            pause = {
                pauses += it
                time += it
                if (isPlaying) position += it
                onPause()
                yield()
            },
        )
        withTimeout(10_000) {
            val job = launch {
                refresh.run(onSlow = {}) { shown += it }
                done.complete(Unit)
            }
            done.await()
            job.cancelAndJoin()
        }
    }

    @Test fun aWholeTrackIsNotAskedForAgain() {
        drive(part("all", null))
        assertEquals(listOf("all"), shown)
        assertEquals(1, asked.size)
        assertTrue(pauses.isEmpty())
    }

    @Test fun aPartIsAskedForAgainEveryMinuteUntilTheWholeTrackIsThere() {
        drive(part("a", 330_000), part("b", 390_000), part("all", null))
        assertEquals(listOf("a", "b", "all"), shown)
        assertEquals(listOf(0L, 60_000L, 120_000L), asked.map { it.first })
        assertEquals(1, mostRunning)
    }

    @Test fun aPartIsReplacedBeforeItEnds() {
        drive(part("short", 100_000), part("all", null))
        // 60 s before its end.
        assertEquals(40_000L, asked[1].first)
    }

    @Test fun aSeekOutOfThePartAsksAtOnce() {
        var sought = false
        drive(part("a", 330_000), part("all", null), onPause = {
            if (!sought) position = 2_000_000
            sought = true
        })
        assertEquals(listOf(0L to 0L, 1_000L to 2_000_000L), asked)
    }

    @Test fun aFailedRepeatKeepsThePartAndTriesAgainAfter15Seconds() {
        drive(part("a", 330_000), fails(failure(404)), fails(IOException()), part("all", null))
        assertEquals(listOf("a", "all"), shown)
        assertEquals(listOf(60_000L, 75_000L, 90_000L), asked.drop(1).map { it.first })
        assertEquals(1, mostRunning)
    }

    @Test fun aServerThatDoesNotAnswerAtFirstIsAskedAgainLessAndLessOften() {
        val late = fails(SocketTimeoutException())
        drive(late, late, fails(failure(503)), late, late, part("all", null))
        assertEquals(listOf(5_000L, 10_000L, 20_000L, 30_000L, 30_000L), pauses)
        assertEquals(listOf("all"), shown)
    }

    @Test fun aTimeoutNeverLeadsToPlainText() {
        assertTrue(isPassing(SocketTimeoutException()))
        assertTrue(isPassing(failure(503)))
        assertFalse(isPassing(failure(404)))
        assertFalse(isPassing(IllegalStateException("libass")))
    }

    @Test fun aLoadThatFailsForGoodIsThrown() {
        val thrown = runCatching { drive(fails(failure(404))) }.exceptionOrNull()
        assertTrue(thrown is AppApiException)
        assertTrue(pauses.isEmpty())
    }

    @Test fun onlyASlowFirstLoadIsTold() = runBlocking {
        suspend fun told(takesMs: Long): List<Boolean> {
            val told = mutableListOf<Boolean>()
            SubtitleRefresh(
                load = {
                    delay(takesMs)
                    TvV1SubtitlePart("all", null)
                },
                position = { 0 },
                now = { 0 },
                slowAfterMs = 200,
            ).run(onSlow = { told += it }) {}
            return told
        }
        assertEquals(listOf(false), told(1))
        assertEquals(listOf(true, false), told(600))
    }

    @Test fun thePauseBeforeAskingAgainHolds() {
        assertFalse(isPartDue(positionMs = 80_000, askedMs = 75_000, untilMs = 100_000, sinceMs = 5_000))
        assertTrue(isPartDue(positionMs = 80_000, askedMs = 75_000, untilMs = 100_000, sinceMs = 15_000))
        assertTrue(isPartDue(positionMs = 500_000, askedMs = 0, untilMs = 330_000, sinceMs = 0))
        assertTrue(isPartDue(positionMs = 0, askedMs = 600_000, untilMs = 900_000, sinceMs = 0))
    }
}
