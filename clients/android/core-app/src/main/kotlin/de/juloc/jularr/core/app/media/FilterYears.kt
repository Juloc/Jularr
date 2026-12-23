package de.juloc.jularr.core.app.media

import kotlin.math.abs

/** The years a filter offers: quick choices counted from today, and a slider from [FIRST] to next year. */
object FilterYears {
    const val FIRST = 1950
    /** The first year of the oldest decade offered on its own; everything before it is one choice. */
    private const val OLDEST_DECADE = 1990

    val older: YearSpan = YearSpan(to = OLDEST_DECADE - 1)

    fun last(thisYear: Int): Int = thisYear + 1

    /** This year, last year, the decades back to the 1990s, older. */
    fun choices(thisYear: Int): List<YearSpan> {
        val decades = generateSequence(YearSpan.decadeOf(thisYear)) { span -> YearSpan.decadeOf(span.from!! - 1) }
            .takeWhile { it.from!! >= OLDEST_DECADE }
        return listOf(YearSpan.of(thisYear), YearSpan.of(thisYear - 1)) + decades + older
    }

    /** Where the two thumbs stand; an open end stands at the end of the slider. */
    fun thumbs(span: YearSpan, thisYear: Int): IntRange {
        val end = last(thisYear)
        val from = (span.from ?: FIRST).coerceIn(FIRST, end)
        return from..(span.to ?: end).coerceIn(from, end)
    }

    /** The span of two thumbs: a thumb at an end of the slider leaves that end open. */
    fun span(thumbs: IntRange, thisYear: Int): YearSpan =
        YearSpan(thumbs.first.takeIf { it > FIRST }, thumbs.last.takeIf { it < last(thisYear) })

    /** Whether a drag that starts at [year] moves the first thumb: the nearer one, or with both alike the one on its way. */
    fun takesFirst(thumbs: IntRange, year: Int, toLater: Boolean): Boolean {
        val first = abs(year - thumbs.first)
        val last = abs(year - thumbs.last)
        return if (first == last) !toLater else first < last
    }

    /** One thumb moved to [year]; it stops at the other one. */
    fun moved(thumbs: IntRange, first: Boolean, year: Int): IntRange =
        if (first) minOf(year, thumbs.last)..thumbs.last else thumbs.first..maxOf(year, thumbs.first)
}

/** How a span of years is said. */
sealed interface YearText {
    data object Any : YearText
    data object Older : YearText
    data class Decade(val first: Int) : YearText
    data class Single(val year: Int) : YearText
    data class From(val year: Int) : YearText
    data class To(val year: Int) : YearText
    data class Between(val from: Int, val to: Int) : YearText
}

fun yearText(span: YearSpan): YearText {
    val from = span.from
    val to = span.to
    val decade = span.decade
    val single = span.single
    return when {
        span.isAny -> YearText.Any
        span == FilterYears.older -> YearText.Older
        decade != null -> YearText.Decade(decade)
        single != null -> YearText.Single(single)
        from == null -> YearText.To(to!!)
        to == null -> YearText.From(from)
        else -> YearText.Between(from, to)
    }
}
