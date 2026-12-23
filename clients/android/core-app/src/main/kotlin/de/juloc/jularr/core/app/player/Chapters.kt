package de.juloc.jularr.core.app.player

import de.juloc.jularr.core.api.playbackextras.TvV1PlaybackChapter

/** A part of the seek bar, as fractions of the running time. */
data class BarSegment(val start: Float, val end: Float)

object Chapters {
    private val countedName = Regex("""(?:chapter|kapitel|chapitre|cap[ií]tulo|capitolo)?\s*\d+""", RegexOption.IGNORE_CASE)

    /** The chapter that runs at [positionMs]; the first one before any has started. */
    fun at(starts: List<Long>, positionMs: Long): Int = starts.indexOfLast { it <= positionMs }.coerceAtLeast(0)

    /** A chapter's own name; files often only say "Chapter 3", and that the app says in the viewer's language itself. */
    fun ownTitle(title: String?): String? = title?.trim()?.takeIf { it.isNotEmpty() && !countedName.matches(it) }

    /** The bar cut at the chapter starts; one piece without chapters or running time. */
    fun barSegments(chapters: List<TvV1PlaybackChapter>, durationMs: Long): List<BarSegment> {
        if (durationMs <= 0) return listOf(BarSegment(0f, 1f))
        val cuts = chapters.map { it.startMs }.filter { it in 1 until durationMs }.distinct().sorted()
        val edges = listOf(0L) + cuts + durationMs
        return edges.zipWithNext { from, to -> BarSegment(from.toFloat() / durationMs, to.toFloat() / durationMs) }
    }

    /** The moment whose picture stands for a chapter: a little into it, as it often starts black. */
    fun pictureAt(chapter: TvV1PlaybackChapter): Long = chapter.startMs + minOf(10_000L, (chapter.endMs - chapter.startMs) / 2)

    /** How much of the chapter has run, 0 to 1. */
    fun progress(chapter: TvV1PlaybackChapter, positionMs: Long): Float =
        ((positionMs - chapter.startMs).toFloat() / (chapter.endMs - chapter.startMs)).coerceIn(0f, 1f)
}
