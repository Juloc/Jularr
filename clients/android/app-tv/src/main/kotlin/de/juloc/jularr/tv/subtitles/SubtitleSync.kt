package de.juloc.jularr.tv.subtitles

import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import de.juloc.jularr.core.player.subtitles.CueTimeline
import de.juloc.jularr.core.player.subtitles.SubtitleTiming
import de.juloc.jularr.tv.player.AudioSync
import de.juloc.jularr.tv.player.AudioSyncMath
import de.juloc.jularr.tv.player.SyncPoint
import de.juloc.jularr.tv.player.TwoPointResult
import kotlin.math.abs

/** "Synchronise subtitles" of one track: the same rule and two-point assistant as the sound's. */
data class SubtitleSync(
    val timing: SubtitleTiming = SubtitleTiming(),
    val remember: Boolean = true,
    val firstPoint: SyncPoint? = null,
    val problem: TwoPointResult? = null,
) {
    /** One press moves 50 ms; a held key moves half a second. */
    fun shiftBy(direction: Int, repeat: Int): SubtitleSync {
        val step = if (repeat < 10) OFFSET_STEP_MS else OFFSET_STEP_MS * 10
        val offset = (timing.offsetMs + direction * step).coerceIn(-SubtitleTiming.MAX_OFFSET_MS, SubtitleTiming.MAX_OFFSET_MS)
        return copy(timing = timing.copy(offsetMs = offset))
    }

    fun tempo(value: Double): SubtitleSync = copy(timing = timing.copy(tempo = value))

    fun tempoBy(direction: Int): SubtitleSync = tempo(AudioSyncMath.stepTempo(timing.tempo, direction))

    /** Null when no line is near: a press far from any line must not move the subtitles by seconds. */
    fun lineStartsNow(timeline: CueTimeline<*>, videoMs: Long): SubtitleSync? {
        val line = timeline.nearestStart(timing.trackTime(videoMs)) ?: return null
        if (abs(timing.videoTime(line) - videoMs) > NEAR_LINE_MS) return null
        return SubtitleTiming.lineStartsNow(timeline, videoMs, timing)?.let { copy(timing = it) }
    }

    fun mark(videoMs: Long): SubtitleSync = copy(firstPoint = point(videoMs), problem = null)

    fun match(videoMs: Long): SubtitleSync {
        val first = firstPoint ?: return this
        return when (val result = AudioSyncMath.twoPoint(first, point(videoMs), SubtitleTiming.MAX_OFFSET_MS)) {
            is TwoPointResult.Matched -> copy(timing = SubtitleTiming(result.sync.offsetMs, result.sync.tempo)).restartPoints()
            else -> copy(problem = result)
        }
    }

    fun restartPoints(): SubtitleSync = copy(firstPoint = null, problem = null)

    fun reset(): SubtitleSync = copy(timing = SubtitleTiming()).restartPoints()

    private fun point(videoMs: Long) = SyncPoint(videoMs, AudioSync(timing.offsetMs, timing.tempo))

    private companion object {
        const val OFFSET_STEP_MS = 50
        const val NEAR_LINE_MS = 5_000L
    }
}

/**
 * Which of the two chosen tracks (0 first, 1 second) the synchronise panel moves, with that track's [state]. Timings are kept
 * for each track of the file.
 */
internal class SyncedTracks {
    private val keys = arrayOfNulls<String>(2)
    private val timings = mutableMapOf<String, SubtitleTiming>()
    private val remembered = mutableMapOf<String, Boolean>()

    var slot by mutableIntStateOf(0)
        private set
    var state by mutableStateOf(SubtitleSync())
        private set

    fun timingOf(key: String?): SubtitleTiming = timings[key] ?: SubtitleTiming()

    /** The timing the server has for a track; what was moved here stays. */
    fun keep(key: String, timing: SubtitleTiming) {
        timings.getOrPut(key) { timing }
    }

    /** A track came into a place or left it. When the moved second one goes, the first is moved again. */
    fun put(index: Int, key: String?) {
        val changed = keys[index] != key
        keys[index] = key
        if (index != slot || (index == 1 && !changed)) return
        if (index == 1) slot = 0
        reload()
    }

    /** Moves the other track from now on; a two-point helper that was running ends. */
    fun choose(index: Int) {
        if (index == slot || keys[index] == null) return
        slot = index
        reload()
    }

    /** Takes [next] for the chosen track and names that track; null when there is none. */
    fun apply(next: SubtitleSync): String? {
        state = next
        val key = keys[slot] ?: return null
        timings[key] = next.timing
        remembered[key] = next.remember
        return key
    }

    private fun reload() {
        val key = keys[slot]
        state = SubtitleSync(timingOf(key), remembered[key] ?: true)
    }
}
