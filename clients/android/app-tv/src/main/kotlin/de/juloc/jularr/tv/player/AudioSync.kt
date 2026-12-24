package de.juloc.jularr.tv.player

import de.juloc.jularr.tv.TvTexts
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

/** Presets and arithmetic of "Ton synchronisieren"; the limits are the server's. */
object AudioSyncMath {
    const val MAX_OFFSET_MS = 10_000
    const val OFFSET_STEP_MS = 10
    const val MIN_TEMPO = 0.90
    const val MAX_TEMPO = 1.10
    const val MIN_POINT_DISTANCE_MS = 60_000L

    const val PAL_TO_FILM = 0.95904
    const val FILM_TO_PAL = 1.04271
    const val FPS24_TO_PAL = 1.04167
    const val PAL_TO_FPS24 = 0.96

    val presets = listOf(1.0, PAL_TO_FILM, FILM_TO_PAL, FPS24_TO_PAL, PAL_TO_FPS24)

    /** One press moves 10 ms; a held key moves faster. */
    fun stepOffset(offsetMs: Int, direction: Int, repeat: Int = 0): Int {
        val step = if (repeat < 10) OFFSET_STEP_MS else OFFSET_STEP_MS * 5
        return (offsetMs + direction * step).coerceIn(-MAX_OFFSET_MS, MAX_OFFSET_MS)
    }

    /** The own value moves on a grid of 0.1 %; a preset between two grid points steps to the next one. */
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
    fun twoPoint(first: SyncPoint, second: SyncPoint, maxOffsetMs: Int = MAX_OFFSET_MS): TwoPointResult {
        val distance = second.videoMs - first.videoMs
        if (abs(distance) < MIN_POINT_DISTANCE_MS) return TwoPointResult.TooClose
        val firstAudio = (first.videoMs - first.sync.offsetMs) * first.sync.tempo
        val secondAudio = (second.videoMs - second.sync.offsetMs) * second.sync.tempo
        val tempo = ((secondAudio - firstAudio) / distance * 1_000_000).roundToLong() / 1_000_000.0
        if (tempo < MIN_TEMPO || tempo > MAX_TEMPO) return TwoPointResult.DoesNotFit
        val offset = (first.videoMs - firstAudio / tempo).roundToInt()
        if (abs(offset) > maxOffsetMs) return TwoPointResult.DoesNotFit
        return TwoPointResult.Matched(AudioSync(offset, tempo))
    }

    /** "+200 ms", and from a full second on in seconds, "−7,36 s". */
    fun offsetText(offsetMs: Int, locale: Locale = TvTexts.locale): String {
        val sign = if (offsetMs > 0) "+" else if (offsetMs < 0) "\u2212" else ""
        val size = abs(offsetMs)
        return sign + if (size < 1_000) "$size ms" else String.format(locale, "%.2f s", size / 1_000.0)
    }

    /** The tempo as the change in percent, "−4,1 %". */
    fun tempoText(tempo: Double, locale: Locale = TvTexts.locale): String {
        val percent = (tempo - 1) * 100
        val sign = if (percent > 0) "+" else if (percent < 0) "\u2212" else ""
        return sign + String.format(locale, "%.1f %%", abs(percent))
    }
}
