package de.juloc.jularr.core.app.remote

import de.juloc.jularr.core.api.remote.RemoteCommandV1
import de.juloc.jularr.core.api.remote.RemoteLaunchV1
import de.juloc.jularr.core.api.remote.RemoteStateV1
import de.juloc.jularr.core.api.remote.RemoteTvV1
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.runBlocking
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class RemoteRulesTest {
    private fun tv(id: String, player: Boolean = false, open: Boolean = true, allowed: Boolean = true) =
        RemoteTvV1(id, id, open, allowed, player)

    private fun state(revision: Long, position: Long = 1_000, playing: Boolean = true) =
        RemoteStateV1(revision, "player", isPlaying = playing, positionMs = position, durationMs = 10_000, speed = 2f)

    @Test fun theBarShowsTheLastSteeredTvElseTheFirstThatPlays() {
        val tvs = listOf(tv("a"), tv("b", player = true), tv("c", player = true))
        assertEquals("c", barTv(tvs, "c")?.id)
        assertEquals("b", barTv(tvs, "a")?.id)
        assertNull(barTv(listOf(tv("a")), "a"))
    }

    @Test fun aTurnedOffTvSaysSoEvenWhenClosed() {
        assertEquals(TvAvailability.TurnedOff, availabilityOf(tv("a", open = false, allowed = false)))
        assertEquals(TvAvailability.NotOpen, availabilityOf(tv("a", open = false)))
    }

    @Test fun thePositionCountsOnOnlyWhilePlayingAndStopsAtTheEnd() {
        val playing = TimedState("a", state(1), 100)
        assertEquals(2_000, playing.positionAt(600))
        assertEquals(10_000, playing.positionAt(60_000))
        assertEquals(1_000, TimedState("a", state(1, playing = false), 100).positionAt(600))
    }

    @Test fun theSameRevisionChangesNothingAndCommandsShowAtOnce() {
        var session = RemoteSession(tvs = listOf(tv("a", player = true))).received("a", state(5), 0)
        session = session.sent("a", RemoteCommandV1("1", "pause"), 500)
        assertFalse(session.playback!!.state.isPlaying)
        assertEquals(2_000, session.playback!!.positionAt(9_000))
        assertEquals(session, session.received("a", state(5), 600))
        session = session.sent("a", RemoteCommandV1("2", "seek", positionMs = 7_000), 700)
        assertEquals(7_000, session.playback!!.positionAt(700))
        assertTrue(session.failed("a", null).playback!!.state.isPlaying)
        assertEquals(1L, session.received("a", state(1), 800).revisionOf("a"))
        assertNull(session.revisionOf("b"))
        assertEquals(3_000, session.received("a", state(6, position = 3_000), 800).playback!!.positionAt(800))
    }

    @Test fun aClosedTvIsUnreachableUntilTheListSaysOpenAgain() {
        val session = RemoteSession(tvs = listOf(tv("a"))).open("a").failed("a", TV_CLOSED_CODE)
        assertTrue(session.unreachable)
        assertFalse(session.withTvs(listOf(tv("a"))).unreachable)
        assertTrue(session.withTvs(listOf(tv("a", open = false))).unreachable)
        val off = RemoteSession(tvs = listOf(tv("a"))).open("a").failed("a", TV_NOT_ALLOWED_CODE)
        assertTrue(off.blocked && !off.unreachable)
        assertFalse(off.withTvs(listOf(tv("a"))).blocked)
    }

    @Test fun thePadHasFiveZonesAndSwipesNeedSomeWay() {
        assertEquals(PadZone.Ok, padZone(150f, 160f, 316f))
        assertEquals(PadZone.Up, padZone(158f, 20f, 316f))
        assertEquals(PadZone.Right, padZone(300f, 158f, 316f))
        assertNull(padZone(5f, 5f, 316f))
        assertEquals(PadZone.Left, swipeZone(-50f, 10f, 40f))
        assertEquals(PadZone.Down, swipeZone(5f, 60f, 40f))
        assertNull(swipeZone(20f, 20f, 40f))
    }

    @Test fun aHeldKeyPressesAtOnceThenRepeatsUntilReleased() = runBlocking {
        val waits = mutableListOf<Long>()
        var presses = 0
        try {
            KeyRepeat.run({ presses++ }) { waits += it; if (waits.size == 4) throw CancellationException() }
        } catch (_: CancellationException) {
        }
        assertEquals(4, presses)
        assertEquals(listOf(400L, 120L, 120L, 120L), waits)
        assertTrue(60_000 / KeyRepeat.INTERVAL_MS < 600)
    }

    @Test fun aLaunchIsTakenOrGivesUp() = runBlocking {
        var tries = 0
        assertTrue(awaitLaunch({ RemoteLaunchV1(isDelivered = ++tries == 3, isExpired = false) }) {})
        assertFalse(awaitLaunch({ RemoteLaunchV1(isDelivered = false, isExpired = true) }) {})
        assertFalse(awaitLaunch({ RemoteLaunchV1(isDelivered = false, isExpired = false) }) {})
    }
}
