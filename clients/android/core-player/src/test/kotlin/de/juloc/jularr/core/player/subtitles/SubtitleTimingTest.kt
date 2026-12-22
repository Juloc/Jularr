package de.juloc.jularr.core.player.subtitles

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class SubtitleTimingTest {
    private val timeline = CueTimeline(
        listOf(TimedCue(10_000, 12_000, "one"), TimedCue(11_000, 20_000, "sign"), TimedCue(30_000, 32_000, "two")),
    )

    private fun shown(videoMs: Long, timing: SubtitleTiming): Pair<List<String>, Long?> {
        var lines = ""
        val source = TextSubtitleSource(CueTimeline(listOf(TimedCue(10_000, 12_000, "one"), TimedCue(30_000, 32_000, "two"))), timing) {
            lines = it
        }
        val next = source.show(videoMs)
        return lines.split('\n').filter { it.isNotEmpty() } to next
    }

    @Test fun overlappingCuesShowTogetherAndEachChangeIsNamed() {
        assertEquals(listOf("one"), timeline.activeAt(10_000).map { it.value })
        assertEquals(listOf("one", "sign"), timeline.activeAt(11_500).map { it.value })
        assertEquals(listOf("sign"), timeline.activeAt(12_000).map { it.value })
        assertEquals(11_000L, timeline.nextChangeAfter(10_000))
        assertEquals(12_000L, timeline.nextChangeAfter(11_000))
        assertEquals(30_000L, timeline.nextChangeAfter(20_000))
        assertNull(timeline.nextChangeAfter(32_000))
    }

    @Test fun aPositiveOffsetShowsLinesLater() {
        val timing = SubtitleTiming(offsetMs = 500)
        assertEquals(emptyList<String>() to 10_500L, shown(10_499, timing))
        assertEquals(listOf("one") to 12_500L, shown(10_500, timing))
    }

    @Test fun aTempoStretchesTheTrackAndTheNamedMomentReachesTheChange() {
        val timing = SubtitleTiming(offsetMs = -700, tempo = 0.95904)
        for (trackMs in listOf(0L, 10_000L, 30_000L, 5_400_000L)) {
            val video = timing.videoTime(trackMs)
            assertTrue(timing.trackTime(video) >= trackMs)
            assertTrue(timing.trackTime(video - 1) < trackMs)
        }
    }

    @Test fun aSeekShowsWhatBelongsThereAtOnce() {
        val timing = SubtitleTiming()
        assertEquals(listOf("two") to 32_000L, shown(31_000, timing))
        assertEquals(listOf("one") to 12_000L, shown(10_500, timing))
        assertEquals(emptyList<String>() to null, shown(60_000, timing))
    }

    @Test fun lineStartsNowMovesTheClosestLineToThisMoment() {
        val current = SubtitleTiming(offsetMs = 1_000, tempo = 1.04)
        val moved = SubtitleTiming.lineStartsNow(timeline, 27_345, current)!!
        assertEquals(current.tempo, moved.tempo, 0.0)
        // The line at track time 30 000 now begins at this very moment.
        assertEquals(27_345.0, moved.videoTime(30_000).toDouble(), 1.0)
    }

    @Test fun lineStartsNowAlsoDelaysAnEarlyLineAndASecondPressChangesNothing() {
        val lines = CueTimeline(listOf(TimedCue(20_000, 22_000, Unit), TimedCue(24_000, 26_000, Unit)))
        val moved = SubtitleTiming.lineStartsNow(lines, 21_500, SubtitleTiming())!!
        assertEquals(1_500, moved.offsetMs)
        assertEquals(moved, SubtitleTiming.lineStartsNow(lines, 21_500, moved))
    }

    @Test fun lineStartsNowNeedsALineWithinReach() {
        assertNull(SubtitleTiming.lineStartsNow(CueTimeline<Unit>(emptyList()), 40_000, SubtitleTiming()))
        assertNull(SubtitleTiming.lineStartsNow(CueTimeline(listOf(TimedCue(700_000, 701_000, Unit))), 0, SubtitleTiming()))
    }

    @Test fun theClockSleepsUntilTheNextChangeButNotWhilePausedAndNeverLong() {
        assertEquals(400L, wakeDelayMs(1_000, 1_800, 2f, isPlaying = true))
        assertEquals(1_000L, wakeDelayMs(0, 90_000, 1f, isPlaying = true))
        assertEquals(1L, wakeDelayMs(500, 500, 1f, isPlaying = true))
        assertNull(wakeDelayMs(0, 500, 1f, isPlaying = false))
        assertNull(wakeDelayMs(0, null, 1f, isPlaying = true))
    }
}
