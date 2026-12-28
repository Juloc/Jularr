package de.juloc.jularr.tv.subtitles

/** Something drawn on the picture, from [top] to [bottom]. */
internal class Span(val top: Float, val bottom: Float)

/** The top of the lower text of a drawn subtitle: the highest of what has its middle in the lower 40 % of [height]. */
internal fun lowerTextTop(spans: List<Span>, height: Float): Float? =
    spans.filter { (it.top + it.bottom) / 2 > height * 0.6f }.minOfOrNull { it.top }

/**
 * Where the second line stands above the first subtitle, in distances from the bottom of the screen. While one text
 * stands there it only ever climbs, so it does not jump with every line below it.
 */
internal class SecondLinePlace {
    private var text = ""
    private var reached = 0

    /** [base] is where it stands with nothing below, [highest] the middle of the screen. */
    fun of(text: String, base: Int, lowerTop: Int?, gap: Int, highest: Int): Int {
        if (text != this.text) {
            this.text = text
            reached = 0
        }
        val wanted = maxOf(base, lowerTop?.plus(gap) ?: base)
        reached = maxOf(reached, wanted.coerceAtMost(maxOf(highest, base)))
        return reached
    }
}
