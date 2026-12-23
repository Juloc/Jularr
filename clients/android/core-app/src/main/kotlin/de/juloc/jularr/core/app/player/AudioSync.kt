package de.juloc.jularr.core.app.player

import java.util.Locale
import kotlin.math.abs
import kotlin.math.roundToInt
import kotlin.math.roundToLong

/** The server's audio sync: video time v plays the file's audio time (v - offset) * tempo. */
data class AudioSync(val offsetMs: Int = 0, val tempo: Double = 1.0) {
    val isNeutral: Boolean get() = offsetMs == 0 && tempo == 1.0
}

/** A place where the viewer moved the sound until it fitted. */
data class SyncPoint(val videoMs: Long, val sync: AudioSync)

sealed interface TwoPointResult {
    data class Matched(val sync: AudioSync) : TwoPointResult
    data object TooClose : TwoPointResult
    data object DoesNotFit : TwoPointResult
}

/** The arithmetic of "adjust audio"; the limits are the server's. */
object AudioSyncMath {
    const val MAX_OFFSET_MS = 10_000
    const val OFFSET_STEP_MS = 10
    const val MIN_TEMPO = 0.90
    const val MAX_TEMPO = 1.10
    const val MIN_POINT_DISTANCE_MS = 60_000L

    fun stepOffset(offsetMs: Int, direction: Int): Int =
        (offsetMs + direction * OFFSET_STEP_MS).coerceIn(-MAX_OFFSET_MS, MAX_OFFSET_MS)

    /** A grid of 0.1 %; a value between two grid points steps to the next one. */
    fun stepTempo(tempo: Double, direction: Int): Double {
        val permille = tempo * 1000
        val onGrid = abs(permille - permille.roundToLong()) < 1e-6
        val next = when {
            onGrid -> permille.roundToLong() + direction
            direction > 0 -> kotlin.math.ceil(permille).toLong()
            else -> kotlin.math.floor(permille).toLong()
        }
        return (next / 1000.0).coerceIn(MIN_TEMPO, MAX_TEMPO)
    }

    /**
     * Each point says which audio time belongs to its video time: (v - offset) * tempo. The line through both gives the tempo
     * and offset that hold for the whole film.
     */
    fun twoPoint(first: SyncPoint, second: SyncPoint): TwoPointResult {
        val distance = second.videoMs - first.videoMs
        if (abs(distance) < MIN_POINT_DISTANCE_MS) return TwoPointResult.TooClose
        val firstAudio = (first.videoMs - first.sync.offsetMs) * first.sync.tempo
        val secondAudio = (second.videoMs - second.sync.offsetMs) * second.sync.tempo
        val tempo = ((secondAudio - firstAudio) / distance * 1_000_000).roundToLong() / 1_000_000.0
        if (tempo < MIN_TEMPO || tempo > MAX_TEMPO) return TwoPointResult.DoesNotFit
        val offset = (first.videoMs - firstAudio / tempo).roundToInt()
        if (abs(offset) > MAX_OFFSET_MS) return TwoPointResult.DoesNotFit
        return TwoPointResult.Matched(AudioSync(offset, tempo))
    }

    fun offsetText(offsetMs: Int): String = (if (offsetMs > 0) "+" else if (offsetMs < 0) "\u2212" else "") + "${abs(offsetMs)} ms"

    /** The tempo in percent of the file's: "100 %", "95,9 %". */
    fun tempoText(tempo: Double, locale: Locale): String {
        val permille = (tempo * 1000).roundToLong()
        return if (permille % 10 == 0L) "${permille / 10} %" else String.format(locale, "%.1f %%", permille / 10.0)
    }
}
