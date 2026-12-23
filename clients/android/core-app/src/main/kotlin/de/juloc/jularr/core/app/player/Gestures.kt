package de.juloc.jularr.core.app.player

/** The arithmetic of the touch gestures on the picture. */
object Gestures {
    const val DOUBLE_TAP_STEP_MS = 10_000L
    /** A second tap within this time on the same side is a double tap. */
    const val DOUBLE_TAP_MS = 300L
    /** A tap within this time after a skip on the same side adds another step. */
    const val SKIP_CHAIN_MS = 700L
    /** A swipe across the whole picture seeks this far. */
    const val SEEK_SPAN_MS = 120_000L
    /** A swipe over this share of the height goes from nothing to full. */
    private const val LEVEL_TRAVEL = 0.75f

    /** -1 for the left half, 1 for the right one. */
    fun side(x: Float, width: Float): Int = if (x < width / 2) -1 else 1

    /** Where a tap lands: the outer thirds jump on a second tap (-1 back, 1 forward), the middle (0) never does. */
    fun tapSide(x: Float, width: Float): Int = when {
        x < width / 3 -> -1
        x > width * 2 / 3 -> 1
        else -> 0
    }

    /** A swipe that begins at an edge belongs to the system. */
    fun inEdge(x: Float, y: Float, width: Float, height: Float, edgeX: Float, edgeY: Float): Boolean =
        x < edgeX || x > width - edgeX || y < edgeY || y > height - edgeY

    /** Brightness or volume after a swipe from [start]; upwards raises it. */
    fun level(start: Float, dragY: Float, height: Float): Float =
        if (height <= 0) start else (start - dragY / (height * LEVEL_TRAVEL)).coerceIn(0f, 1f)

    fun seekTarget(startMs: Long, dragX: Float, width: Float, durationMs: Long): Long {
        if (width <= 0 || durationMs <= 0) return startMs
        val span = minOf(SEEK_SPAN_MS, durationMs)
        return (startMs + (dragX / width * span).toLong()).coerceIn(0L, durationMs)
    }

    /** Above 1 the fingers spread: fill the screen; a small wobble changes nothing. */
    fun fillAfterPinch(zoom: Float, fill: Boolean): Boolean = when {
        zoom > 1.1f -> true
        zoom < 0.9f -> false
        else -> fill
    }
}

/** Double taps add up: two quick ones on a side are one step, each further tap one step more. */
class SkipTaps(private val stepMs: (side: Int) -> Long = { Gestures.DOUBLE_TAP_STEP_MS }) {
    private var side = 0
    private var at = 0L
    private var total = 0L

    /** True while a further single tap on [side] still adds to the skip. */
    fun continues(tapSide: Int, nowMs: Long): Boolean = tapSide == side && nowMs - at <= Gestures.SKIP_CHAIN_MS

    /** Ends the run: the next step starts over. */
    fun reset() {
        side = 0
    }

    /** The total of this run in milliseconds, after one more step. */
    fun add(tapSide: Int, nowMs: Long): Long {
        total = if (continues(tapSide, nowMs)) total + stepMs(tapSide) else stepMs(tapSide)
        side = tapSide
        at = nowMs
        return total
    }
}

/** What a tap on the picture does. */
sealed interface PictureTap {
    /** Show or hide the controls. */
    data object Toggle : PictureTap

    /** Jump to one side; [totalMs] is how far this run of taps has gone. */
    data class Jump(val side: Int, val totalMs: Long) : PictureTap
}

/**
 * The controls react to the first tap at once. A second tap on the same side soon after is a jump, and further taps jump on.
 * Taps in the middle only ever toggle.
 */
class PictureTaps(stepMs: (side: Int) -> Long = { Gestures.DOUBLE_TAP_STEP_MS }) {
    private val skips = SkipTaps(stepMs)
    /** The side of a first tap that a second one may still turn into a jump; 0 for none. */
    private var first = 0
    private var at = 0L

    fun tap(side: Int, nowMs: Long): PictureTap {
        val second = side == first && nowMs - at <= Gestures.DOUBLE_TAP_MS
        if (side != 0 && (second || skips.continues(side, nowMs))) {
            first = 0
            return PictureTap.Jump(side, skips.add(side, nowMs))
        }
        skips.reset()
        first = side
        at = nowMs
        return PictureTap.Toggle
    }
}
