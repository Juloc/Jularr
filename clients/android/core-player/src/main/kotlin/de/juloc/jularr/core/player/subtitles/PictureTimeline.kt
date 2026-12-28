package de.juloc.jularr.core.player.subtitles

/** A read picture packet: its place in the store and what it says about its own time on screen. */
internal data class PictureSample(val index: Int, val startMs: Long, val isClear: Boolean = false, val stopAfterMs: Long? = null)

/** A picture stays until the next packet, at most until it says so itself or [longestMs] have passed. */
internal fun pictureTimeline(samples: List<PictureSample>, longestMs: Long): CueTimeline<Int> {
    val ordered = samples.sortedBy { it.startMs }
    return CueTimeline(
        ordered.mapIndexedNotNull { at, sample ->
            if (sample.isClear) return@mapIndexedNotNull null
            val own = sample.startMs + (sample.stopAfterMs?.takeIf { it > 0 } ?: longestMs)
            val next = ordered.getOrNull(at + 1)?.startMs ?: own
            TimedCue(sample.startMs, minOf(own, next), sample.index)
        },
    )
}
