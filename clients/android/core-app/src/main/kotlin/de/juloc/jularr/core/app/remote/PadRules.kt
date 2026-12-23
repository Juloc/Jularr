package de.juloc.jularr.core.app.remote

import kotlinx.coroutines.delay
import kotlin.math.abs
import kotlin.math.hypot

/** The parts of the round pad; [key] is the TV's name for the press. */
enum class PadZone(val key: String) { Up("up"), Down("down"), Left("left"), Right("right"), Ok("ok") }

/** OK's share of the pad's radius, as drawn. */
const val PAD_OK_SHARE = 66f / 158f

/** Which part of a pad [size] wide was touched; null in the corners outside the circle. */
fun padZone(x: Float, y: Float, size: Float): PadZone? {
    val radius = size / 2
    val dx = x - radius
    val dy = y - radius
    val distance = hypot(dx, dy)
    return when {
        distance > radius -> null
        distance <= radius * PAD_OK_SHARE -> PadZone.Ok
        abs(dx) > abs(dy) -> if (dx > 0) PadZone.Right else PadZone.Left
        else -> if (dy > 0) PadZone.Down else PadZone.Up
    }
}

/** The direction of a swipe of at least [threshold]; null for a shorter move. */
fun swipeZone(dx: Float, dy: Float, threshold: Float): PadZone? = when {
    maxOf(abs(dx), abs(dy)) < threshold -> null
    abs(dx) > abs(dy) -> if (dx > 0) PadZone.Right else PadZone.Left
    else -> if (dy > 0) PadZone.Down else PadZone.Up
}

/** A held arrow: once at once, then again after a moment and steadily, well below the server's 600 a minute. */
object KeyRepeat {
    const val FIRST_MS = 400L
    const val INTERVAL_MS = 120L

    /** Runs until cancelled, which is the finger lifting. */
    suspend fun run(press: () -> Unit, wait: suspend (Long) -> Unit = { delay(it) }) {
        press()
        wait(FIRST_MS)
        while (true) {
            press()
            wait(INTERVAL_MS)
        }
    }
}
