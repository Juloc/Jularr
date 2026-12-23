package de.juloc.jularr.core.player.subtitles

import kotlin.math.abs

/** Something shown from [startMs] until before [endMs] of the track's own time. */
data class TimedCue<T>(val startMs: Long, val endMs: Long, val value: T)

/** The cues of one track, searchable by time. Cues may overlap. */
class CueTimeline<T>(cues: List<TimedCue<T>>) {
    private val cues = cues.filter { it.endMs > it.startMs }.sortedBy { it.startMs }
    private val longestMs = this.cues.maxOfOrNull { it.endMs - it.startMs } ?: 0L

    val size: Int get() = cues.size

    /** The cues on screen at [timeMs], in the order they started. */
    fun activeAt(timeMs: Long): List<TimedCue<T>> {
        var index = firstStartingAfter(timeMs) - 1
        val active = ArrayList<TimedCue<T>>(2)
        while (index >= 0 && cues[index].startMs > timeMs - longestMs - 1) {
            if (cues[index].endMs > timeMs) active.add(cues[index])
            index--
        }
        active.reverse()
        return active
    }

    fun nextStartAfter(timeMs: Long): Long? = cues.getOrNull(firstStartingAfter(timeMs))?.startMs

    /** The start closest to [timeMs], before or after it. */
    fun nearestStart(timeMs: Long): Long? {
        val index = firstStartingAfter(timeMs)
        return listOfNotNull(cues.getOrNull(index - 1), cues.getOrNull(index)).minByOrNull { abs(it.startMs - timeMs) }?.startMs
    }

    /** The next moment at which [activeAt] gives something else; null when never again. */
    fun nextChangeAfter(timeMs: Long): Long? {
        val start = nextStartAfter(timeMs)
        val end = activeAt(timeMs).minOfOrNull { it.endMs }
        return if (start == null) end else if (end == null) start else minOf(start, end)
    }

    private fun firstStartingAfter(timeMs: Long): Int {
        var low = 0
        var high = cues.size
        while (low < high) {
            val middle = (low + high) ushr 1
            if (cues[middle].startMs <= timeMs) low = middle + 1 else high = middle
        }
        return low
    }
}
