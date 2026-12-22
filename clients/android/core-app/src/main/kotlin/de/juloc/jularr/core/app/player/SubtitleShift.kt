package de.juloc.jularr.core.app.player

import java.util.Locale

/** Moves the subtitles in time by rewriting the cue times of the WebVTT text. */
object SubtitleShift {
    const val STEP_MS = 100
    const val MAX_MS = 60_000

    private val timing = Regex("""^((?:\d+:)?\d{2}:\d{2}\.\d{3})([ \t]+-->[ \t]+)((?:\d+:)?\d{2}:\d{2}\.\d{3})""", RegexOption.MULTILINE)

    fun step(shiftMs: Int, direction: Int): Int = (shiftMs + direction * STEP_MS).coerceIn(-MAX_MS, MAX_MS)

    fun apply(vtt: String, shiftMs: Int): String {
        if (shiftMs == 0) return vtt
        return timing.replace(vtt) { match ->
            val (from, arrow, to) = match.destructured
            format(parse(from) + shiftMs) + arrow + format(parse(to) + shiftMs)
        }
    }

    private fun parse(time: String): Long {
        val parts = time.substringBefore('.').split(':').map(String::toLong)
        return parts.fold(0L) { total, part -> total * 60 + part } * 1000 + time.substringAfter('.').toLong()
    }

    private fun format(valueMs: Long): String {
        val value = valueMs.coerceAtLeast(0)
        return String.format(Locale.ROOT, "%02d:%02d:%02d.%03d", value / 3_600_000, value / 60_000 % 60, value / 1000 % 60, value % 1000)
    }
}
