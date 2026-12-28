package de.juloc.jularr.core.app.player

/** One line of dialogue as plain text, on the track's own time. */
data class SubtitleCue(val startMs: Long, val endMs: Long, val text: String)

/** Reads WebVTT into plain cues: tags are taken off, the usual entities decoded, everything that is not a cue skipped. */
object WebVtt {
    private val timing = Regex("""^\s*((?:\d+:)?\d{1,2}:\d{2}\.\d{3})[ \t]+-->[ \t]+((?:\d+:)?\d{1,2}:\d{2}\.\d{3})""")
    private val tag = Regex("<[^>]*>")
    private val entity = Regex("&(amp|lt|gt|nbsp);")
    private val notCues = Regex("""^(NOTE|STYLE|REGION)(\s.*)?$""")

    fun parse(vtt: String): List<SubtitleCue> {
        val cues = ArrayList<SubtitleCue>()
        val block = ArrayList<String>()
        fun close() {
            cue(block)?.let(cues::add)
            block.clear()
        }
        for (line in vtt.removePrefix("\uFEFF").lineSequence()) {
            if (line.isBlank()) close() else block.add(line)
        }
        close()
        // Stable: cues that start together stay in the order of the file.
        return cues.sortedBy { it.startMs }
    }

    private fun cue(block: List<String>): SubtitleCue? {
        if (block.isEmpty() || notCues.matches(block.first())) return null
        val at = block.indexOfFirst { "-->" in it }
        if (at < 0) return null
        val (from, to) = timing.find(block[at])?.destructured ?: return null
        val text = plain(block.subList(at + 1, block.size).joinToString("\n"))
        return if (text.isBlank()) null else SubtitleCue(time(from), time(to), text)
    }

    private fun plain(text: String): String = entity.replace(tag.replace(text, "")) {
        when (it.groupValues[1]) {
            "amp" -> "&"
            "lt" -> "<"
            "gt" -> ">"
            else -> "\u00A0"
        }
    }

    private fun time(value: String): Long {
        val parts = value.substringBefore('.').split(':').map(String::toLong)
        return parts.fold(0L) { total, part -> total * 60 + part } * 1000 + value.substringAfter('.').toLong()
    }
}

/**
 * The cues of one track, found by the player's position. A positive shift shows them later. Cues that overlap stand under each
 * other in the order they start.
 */
class CueList(cues: List<SubtitleCue> = emptyList()) {
    val cues: List<SubtitleCue> = cues.sortedBy { it.startMs }
    /** The latest end up to each cue, so a search back knows where to stop. */
    private val reach = LongArray(this.cues.size).also { ends ->
        var end = Long.MIN_VALUE
        this.cues.forEachIndexed { index, cue ->
            end = maxOf(end, cue.endMs)
            ends[index] = end
        }
    }
    private val changes: LongArray = this.cues.flatMap { listOf(it.startMs, it.endMs) }.toLongArray().apply { sort() }

    /** A part of the track that came later; a cue that both have stays once. */
    fun plus(more: List<SubtitleCue>): CueList = CueList((cues + more).distinct())

    fun textAt(positionMs: Long, shiftMs: Int = 0): String {
        val time = positionMs - shiftMs
        var low = 0
        var high = cues.size
        while (low < high) {
            val middle = (low + high) / 2
            if (cues[middle].startMs <= time) low = middle + 1 else high = middle
        }
        val found = ArrayList<String>()
        var index = low - 1
        while (index >= 0 && reach[index] > time) {
            if (cues[index].endMs > time) found.add(cues[index].text)
            index--
        }
        return found.asReversed().joinToString("\n")
    }

    /** The player position at which what is shown may change next; null: never again. */
    fun nextChange(positionMs: Long, shiftMs: Int = 0): Long? {
        val time = positionMs - shiftMs
        var low = 0
        var high = changes.size
        while (low < high) {
            val middle = (low + high) / 2
            if (changes[middle] <= time) low = middle + 1 else high = middle
        }
        return changes.getOrNull(low)?.plus(shiftMs)
    }
}
