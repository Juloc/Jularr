package de.juloc.jularr.tv.remote

import de.juloc.jularr.core.api.playback.TvRemoteNextV1
import de.juloc.jularr.core.api.playback.TvRemoteStateV1
import de.juloc.jularr.core.api.playback.TvRemoteV1Client
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.awaitCancellation
import kotlinx.coroutines.cancel
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.launch
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withTimeout
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import java.util.Collections

class RemoteReporterTest {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Default)
    private val sent = Collections.synchronizedList(mutableListOf<Pair<Long, TvRemoteStateV1>>())
    private val states = MutableStateFlow(TvRemoteStateV1())

    @After fun tearDown() = scope.cancel()

    private fun time() = System.nanoTime() / 1_000_000

    private fun reporter(beatMs: Long = 60_000, fail: () -> Boolean = { false }) = RemoteReporter(
        send = {
            if (fail()) error("down")
            sent += time() to it
        },
        onUnauthorized = {},
        now = ::time,
        gapMs = 100,
        beatMs = beatMs,
    )

    private fun playing(positionMs: Long, title: String = "a") =
        TvRemoteStateV1(screen = "player", title = title, isPlaying = true, positionMs = positionMs)

    private fun check(block: suspend () -> Unit) = runBlocking { withTimeout(20_000) { block() } }
    private suspend fun until(done: () -> Boolean) { while (!done()) delay(5) }

    @Test fun aChangeGoesAtOnce_ManyAreThrottledAndTheLastIsNotLost() = check {
        scope.launch { reporter().run(states) }
        until { sent.size == 1 }
        for (title in listOf("b", "c", "d", "e")) states.value = TvRemoteStateV1(title = title)
        until { sent.lastOrNull()?.second?.title == "e" }
        delay(250)
        assertEquals("e", sent.last().second.title)
        assertTrue(sent.size <= 3)
        sent.zipWithNext().forEach { (a, b) -> assertTrue(b.first - a.first >= 95) }
    }

    @Test fun thePositionMovingOnIsNoChange_ASeekIs() = check {
        states.value = playing(1_000)
        scope.launch { reporter().run(states) }
        until { sent.size == 1 }
        states.value = playing(1_400)
        delay(250)
        assertEquals(1, sent.size)
        states.value = playing(90_000)
        until { sent.size == 2 }
        assertEquals(90_000L, sent.last().second.positionMs)
    }

    @Test fun aRunningFilmIsReportedAgainAfterTheBeat_APausedOneIsNot() = check {
        states.value = playing(1_000)
        scope.launch { reporter(beatMs = 150).run(states) }
        until { sent.size >= 3 }
        states.value = playing(1_000).copy(isPlaying = false)
        until { !sent.last().second.isPlaying }
        val count = sent.size
        delay(400)
        assertEquals(count, sent.size)
    }

    @Test fun aFailedReportIsSentAgain() = check {
        var calls = 0
        scope.launch { reporter(fail = { ++calls == 1 }).run(states) }
        until { sent.size == 1 }
    }

    @Test fun switchedOffNothingIsSent() = check {
        var reported = 0
        val remote = object : TvRemoteV1Client {
            override suspend fun next(isAllowed: Boolean, waitSeconds: Int): TvRemoteNextV1 = awaitCancellation()
            override suspend fun report(state: TvRemoteStateV1) { reported++ }
        }
        val link = RemoteLink(remote, { null }, {}, {}, {}, ::time)
        val job = scope.launch { runRemote(false, link, RemoteReporter(remote::report, {}, ::time), states) }
        states.value = playing(1_000)
        delay(300)
        job.cancel()
        assertEquals(0, reported)
    }

    @Test fun languagesAreTwoLettersOrNone() {
        assertEquals("ja", twoLetterLanguage("jpn"))
        assertEquals("de", twoLetterLanguage("ger"))
        assertEquals("pt", twoLetterLanguage("pt-BR"))
        assertEquals("en", twoLetterLanguage("EN"))
        assertEquals(null, twoLetterLanguage("und"))
        assertEquals(null, twoLetterLanguage(null))
    }
}
