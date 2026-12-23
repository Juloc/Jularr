package de.juloc.jularr.tv.player

import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import java.util.Locale

class AudioSyncTest {
    /** The offset a viewer would set at video time [v] when the right sync is [truth] and only the offset can be moved. */
    private fun offsetAt(v: Long, truth: AudioSync, tempo: Double = 1.0): SyncPoint {
        val audio = (v - truth.offsetMs) * truth.tempo
        return SyncPoint(v, AudioSync(Math.round(v - audio / tempo).toInt(), tempo))
    }

    @Test fun twoPointsGiveTheTempoAndOffsetThatHoldForTheWholeFilm() {
        val truth = AudioSync(offsetMs = 500, tempo = AudioSyncMath.PAL_TO_FILM)
        val result = AudioSyncMath.twoPoint(offsetAt(60_000, truth), offsetAt(180_000, truth)) as TwoPointResult.Matched
        assertEquals(truth.tempo, result.sync.tempo, 0.00002)
        assertEquals(truth.offsetMs.toDouble(), result.sync.offsetMs.toDouble(), 3.0)
    }

    @Test fun aSoundThatNeedsMoreDelayLaterRunsTooFast() {
        val result = AudioSyncMath.twoPoint(
            SyncPoint(60_000, AudioSync(0)),
            SyncPoint(660_000, AudioSync(600)),
        ) as TwoPointResult.Matched
        assertEquals(0.999, result.sync.tempo, 0.000001)
    }

    @Test fun pointsMayBeSetWithATempoAlreadyInPlace() {
        val truth = AudioSync(offsetMs = -800, tempo = 1.04)
        val result = AudioSyncMath.twoPoint(offsetAt(100_000, truth, 1.04271), offsetAt(400_000, truth, 1.04271)) as TwoPointResult.Matched
        assertEquals(1.04, result.sync.tempo, 0.00002)
        assertEquals(-800.0, result.sync.offsetMs.toDouble(), 3.0)
    }

    @Test fun pointsTooCloseOrImpossibleAreRefused() {
        assertEquals(TwoPointResult.TooClose, AudioSyncMath.twoPoint(SyncPoint(0, AudioSync()), SyncPoint(59_999, AudioSync(10))))
        assertEquals(TwoPointResult.DoesNotFit, AudioSyncMath.twoPoint(SyncPoint(60_000, AudioSync()), SyncPoint(120_000, AudioSync(9_000))))
    }

    @Test fun presetsAreTheFrameRateRatiosInsideTheServersLimits() {
        assertEquals(25.0 * 1001 / 24000, AudioSyncMath.FILM_TO_PAL, 0.000005)
        assertEquals(24000.0 / 1001 / 25, AudioSyncMath.PAL_TO_FILM, 0.000005)
        assertEquals(25.0 / 24, AudioSyncMath.FPS24_TO_PAL, 0.000005)
        assertEquals(24.0 / 25, AudioSyncMath.PAL_TO_FPS24, 0.000001)
        assertTrue(AudioSyncMath.presets.all { it in AudioSyncMath.MIN_TEMPO..AudioSyncMath.MAX_TEMPO })
    }

    @Test fun stepsStayInTheLimits() {
        assertEquals(130, AudioSyncMath.stepOffset(120, 1))
        assertEquals(70, AudioSyncMath.stepOffset(120, -1, repeat = 10))
        assertEquals(10_000, AudioSyncMath.stepOffset(9_995, 1))
        assertEquals(1.001, AudioSyncMath.stepTempo(1.0, 1), 0.0)
        assertEquals(0.96, AudioSyncMath.stepTempo(0.959, 1), 0.0)
        assertEquals(0.959, AudioSyncMath.stepTempo(AudioSyncMath.PAL_TO_FILM, -1), 0.0)
        assertEquals(0.90, AudioSyncMath.stepTempo(0.90, -1), 0.0)
    }

    @Test fun valuesReadTheWayTheViewerThinks() {
        assertEquals("+120 ms", AudioSyncMath.offsetText(120))
        assertEquals("\u221230 ms", AudioSyncMath.offsetText(-30))
        assertEquals("+999 ms", AudioSyncMath.offsetText(999))
        assertEquals("\u22127,36 s", AudioSyncMath.offsetText(-7_360, java.util.Locale.GERMANY))
        assertEquals("+1.00 s", AudioSyncMath.offsetText(1_000, java.util.Locale.US))
        assertEquals("\u22124,1 %", AudioSyncMath.tempoText(AudioSyncMath.PAL_TO_FILM, Locale.GERMANY))
        assertEquals("+0,1 %", AudioSyncMath.tempoText(1.001, Locale.GERMANY))
    }
}
