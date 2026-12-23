package de.juloc.jularr.tv.subtitles

import androidx.compose.ui.unit.IntSize
import de.juloc.jularr.core.api.AppApiException
import de.juloc.jularr.core.api.playbackextras.TvV1PlaybackTrack
import de.juloc.jularr.core.player.subtitles.CueTimeline
import de.juloc.jularr.core.player.subtitles.SubtitleTiming
import de.juloc.jularr.core.player.subtitles.TimedCue
import de.juloc.jularr.tv.player.TwoPointResult
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class SubtitleLogicTest {
    private fun track(key: String, known: Boolean = true, picture: Boolean = false) = TvV1PlaybackTrack(
        key, 3, "de", null, null, false, false, !picture, false, isPicture = picture, hasSubtitleTools = known,
    )

    /** The shift a viewer would set at [videoMs] when [truth] is the right timing and only the shift can be moved. */
    private fun shiftedTo(state: SubtitleSync, videoMs: Long, truth: SubtitleTiming): SubtitleSync {
        val offset = videoMs - Math.round((videoMs - truth.offsetMs) * truth.tempo / state.timing.tempo)
        return state.copy(timing = state.timing.copy(offsetMs = offset.toInt()))
    }

    @Test fun anActionChangesAndNamesOnlyTheChosenTrack() {
        val synced = SyncedTracks()
        synced.put(0, "de")
        synced.put(1, "en")
        synced.choose(1)
        assertEquals("en", synced.apply(synced.state.shiftBy(1, 0)))
        assertEquals(50, synced.timingOf("en").offsetMs)
        assertEquals(0, synced.timingOf("de").offsetMs)
        synced.choose(0)
        assertEquals(0, synced.state.timing.offsetMs)
    }

    @Test fun theChoiceFallsBackToTheFirstWhenTheSecondGoesOrChanges() {
        val synced = SyncedTracks()
        synced.put(0, "de")
        synced.choose(1)
        assertEquals(0, synced.slot)
        synced.put(1, "en")
        synced.choose(1)
        synced.apply(synced.state.mark(1_000))
        synced.put(1, "en")
        assertEquals(1, synced.slot)
        synced.put(1, "ja")
        assertEquals(0, synced.slot)
        synced.put(1, "en")
        synced.choose(1)
        // A two-point helper belongs to one track.
        assertNull(synced.state.firstPoint)
        synced.put(1, null)
        assertEquals(0, synced.slot)
    }

    @Test fun twoPointsGiveTempoAndShiftBeyondTheSoundsLimit() {
        val truth = SubtitleTiming(offsetMs = 45_000, tempo = 1.04271)
        var state = shiftedTo(SubtitleSync(), 120_000, truth).mark(120_000)
        state = shiftedTo(state, 2_400_000, truth).match(2_400_000)
        assertEquals(truth.tempo, state.timing.tempo, 0.00002)
        assertEquals(truth.offsetMs.toDouble(), state.timing.offsetMs.toDouble(), 5.0)
        assertNull(state.firstPoint)
    }

    @Test fun pointsTooCloseAreRefusedAndTheFirstOneStays() {
        val state = SubtitleSync().mark(1_000).match(30_000)
        assertEquals(TwoPointResult.TooClose, state.problem)
        assertEquals(1_000L, state.firstPoint?.videoMs)
    }

    @Test fun oneStepIsSmallAHeldKeyIsFasterAndTheServersLimitsHold() {
        assertEquals(50, SubtitleSync().shiftBy(1, 0).timing.offsetMs)
        assertEquals(-500, SubtitleSync().shiftBy(-1, 20).timing.offsetMs)
        val far = SubtitleSync(SubtitleTiming(offsetMs = 599_900)).shiftBy(1, 20)
        assertEquals(600_000, far.timing.offsetMs)
    }

    @Test fun lineStartsNowAndResetChangeTheTiming() {
        val lines = CueTimeline(listOf(TimedCue(20_000, 21_000, Unit)))
        val moved = SubtitleSync().lineStartsNow(lines, 19_200)!!
        assertEquals(-800, moved.timing.offsetMs)
        assertEquals(SubtitleTiming(), moved.reset().timing)
    }

    @Test fun lineStartsNowTakesOnlyALineWithinFiveSeconds() {
        val lines = CueTimeline(listOf(TimedCue(20_000, 21_000, Unit)))
        assertEquals(-5_000, SubtitleSync().lineStartsNow(lines, 15_000)?.timing?.offsetMs)
        assertNull(SubtitleSync().lineStartsNow(lines, 14_999))
        assertEquals(5_000, SubtitleSync().lineStartsNow(lines, 25_000)?.timing?.offsetMs)
        assertNull(SubtitleSync().lineStartsNow(lines, 25_001))
    }

    @Test fun anOlderServerIsKnownByItsTracksAndA404TakesOneFunctionAway() {
        assertEquals(SubtitleServer(), SubtitleServer.of(listOf(track("s2", known = false))))
        val server = SubtitleServer.of(listOf(track("s2")))
        assertEquals(SubtitleServer(canSearch = true, canRemember = true, keepsChoice = true), server)
        val gone = server.after(SubtitleCall.TIMING, AppApiException(404, "x", "x", null, "gone"))
        assertFalse(gone.canRemember)
        assertTrue(gone.canSearch && gone.keepsChoice)
        assertEquals(server, server.after(SubtitleCall.SEARCH, AppApiException(503, "x", "x", null, "busy")))
        assertFalse(server.after(SubtitleCall.SEARCH, AppApiException(404, "x", "x", null, "gone")).canSearch)
        assertFalse(server.after(SubtitleCall.CHOICE, AppApiException(404, "x", "x", null, "gone")).keepsChoice)
    }

    @Test fun picturesAreShownAlthoughOlderAppsMustSkipThem() {
        assertTrue(track("s3", picture = true).isShowable)
    }

    @Test fun appearanceStepsStopAtTheEndsAndResetKeepsTheSecondOne() {
        val look = SubtitleAppearance().step(AppearanceField.SIZE, 1).step(AppearanceField.SIZE, 1).step(AppearanceField.SIZE, 1)
        assertEquals(SubtitleSize.HUGE, look.size)
        assertEquals(SubtitleBackground.OFF, look.step(AppearanceField.BACKGROUND, -1).background)
        val reset = look.step(AppearanceField.SECOND_PLACE, 1).reset()
        assertEquals(SubtitleSize.MEDIUM, reset.size)
        assertEquals(SecondPlace.TOP, reset.secondPlace)
    }

    @Test fun libassColoursAndFrameSizes() {
        assertEquals(0xFFFFCC00.toInt(), assColorToArgb(0xFFCC0000.toInt()))
        assertEquals(0x7F000000, assColorToArgb(0x00000080))
        assertEquals(IntSize(1280, 720), styledFrameSize(IntSize(3840, 2160), lowMemory = true))
        assertEquals(IntSize(1920, 1080), styledFrameSize(IntSize(3840, 2160), lowMemory = false))
        assertEquals(IntSize(960, 540), styledFrameSize(IntSize(960, 540), lowMemory = true))
        assertEquals(IntSize.Zero, styledFrameSize(IntSize.Zero, lowMemory = true))
    }
}
