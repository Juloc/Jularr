package de.juloc.jularr.core.app.player

/**
 * What of one subtitle track is here. A server may send a track in parts: each reaches from a little before the asked position
 * up to the end it names. All positions are on the track's own time.
 */
class SubtitleParts {
    var cues = CueList()
        private set
    private var known = emptyList<LongRange>()
    private var whole = false

    /** Some part has arrived. */
    val isStarted: Boolean get() = whole || known.isNotEmpty()

    /** A part asked at [askedMs]; [untilMs] null means it is the whole track. */
    fun add(askedMs: Long, untilMs: Long?, found: List<SubtitleCue>) {
        cues = cues.plus(found)
        if (untilMs == null) {
            whole = true
            return
        }
        val from = (askedMs - BEFORE_MS).coerceAtLeast(0)
        if (untilMs < from) return
        val merged = ArrayList<LongRange>()
        (known + listOf(from..untilMs)).sortedBy { it.first }.forEach { range ->
            val last = merged.lastOrNull()
            if (last != null && range.first <= last.last) {
                merged[merged.lastIndex] = last.first..maxOf(last.last, range.last)
            } else {
                merged.add(range)
            }
        }
        known = merged
    }

    fun covers(positionMs: Long): Boolean = whole || rangeAt(positionMs) != null

    /** The position to ask for: the end of the known part to go on from it, else where the player is. */
    fun askAt(positionMs: Long): Long = rangeAt(positionMs)?.last ?: positionMs.coerceAtLeast(0)

    /** How much further the track may play before more has to be asked for; 0: now, null: never. */
    fun dueInMs(positionMs: Long): Long? {
        if (whole) return null
        val range = rangeAt(positionMs) ?: return 0
        return (range.last - AHEAD_MS - positionMs).coerceAtLeast(0)
    }

    private fun rangeAt(positionMs: Long): LongRange? = known.firstOrNull { positionMs.coerceAtLeast(0) in it }

    companion object {
        /** A part starts this far before the position it was asked for. */
        const val BEFORE_MS = 30_000L
        /** The next part is asked for this long before the known one ends. */
        const val AHEAD_MS = 60_000L
    }
}
