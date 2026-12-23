package de.juloc.jularr.tv.subtitles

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
