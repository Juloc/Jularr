package de.juloc.jularr.core.player.subtitles

import kotlin.math.ceil
import kotlin.math.floor
import kotlin.math.roundToLong

/**
 * A line is due at video time v when the track's own time is `(v - offsetMs) * tempo`: a positive offset shows the
 * subtitles later, as with the sound.
 */
data class SubtitleTiming(val offsetMs: Int = 0, val tempo: Double = 1.0) {
    fun trackTime(videoMs: Long): Long = floor((videoMs - offsetMs) * tempo + ROUNDING).toLong()

    /** The first video time at which the track has reached [trackMs]. */
    fun videoTime(trackMs: Long): Long = ceil(trackMs / tempo - ROUNDING).toLong() + offsetMs

    companion object {
        const val MAX_OFFSET_MS = 600_000
        private const val ROUNDING = 1e-6

        /**
         * "This line starts now": the offset with which the next line, seen from [videoMs] under [current], begins at
         * [videoMs]. Null when no line follows or it lies further away than the server keeps.
         */
        fun lineStartsNow(timeline: CueTimeline<*>, videoMs: Long, current: SubtitleTiming): SubtitleTiming? {
            val next = timeline.nextStartAfter(current.trackTime(videoMs)) ?: return null
            val offset = videoMs - (next / current.tempo).roundToLong()
            if (offset < -MAX_OFFSET_MS || offset > MAX_OFFSET_MS) return null
            return current.copy(offsetMs = offset.toInt())
        }
    }
}
