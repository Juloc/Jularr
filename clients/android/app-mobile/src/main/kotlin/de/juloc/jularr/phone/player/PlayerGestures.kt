package de.juloc.jularr.phone.player

import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.gestures.awaitFirstDown
import androidx.compose.foundation.gestures.calculateZoom
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.input.pointer.PointerInputScope
import androidx.compose.ui.input.pointer.positionChange
import de.juloc.jularr.core.app.player.Gestures
import de.juloc.jularr.core.app.player.HoldSpeed
import kotlin.math.abs

/** What the touches on the picture mean; [width] and [height] are those of the picture. */
internal interface PictureTouches {
    fun tap(x: Float, width: Float)
    /** The finger rests; false when holding does nothing now. */
    fun holdStart(): Boolean
    fun holdEnd()
    fun seekStart()
    fun seek(dragX: Float, width: Float)
    fun seekEnd()
    fun levelStart(volume: Boolean)
    fun level(dragY: Float, height: Float)
    fun levelEnd()
    fun pinch(zoom: Float)
}

private enum class Swipe { SEEK, LEVEL, PINCH }

/** One finger taps, holds or swipes, two pinch. A swipe that begins at an edge is left to the system. */
internal suspend fun PointerInputScope.pictureTouches(edgeX: Float, edgeY: Float, touches: () -> PictureTouches) = awaitEachGesture {
    val down = awaitFirstDown()
    val width = size.width.toFloat()
    val height = size.height.toFloat()
    val edge = Gestures.inEdge(down.position.x, down.position.y, width, height, edgeX, edgeY)
    var swipe: Swipe? = null
    var drag = Offset.Zero
    var zoom = 1f
    var moved = false
    var cancelled = false
    var held = false
    var holdTried = false
    var last = down.uptimeMillis
    try {
        while (true) {
            val event = if (!holdTried && !moved && swipe == null) {
                withTimeoutOrNull(HoldSpeed.HOLD_MS - (last - down.uptimeMillis)) { awaitPointerEvent() }
            } else {
                awaitPointerEvent()
            }
            if (event == null) {
                holdTried = true
                held = touches().holdStart()
                continue
            }
            last = event.changes.first().uptimeMillis
            val pressed = event.changes.filter { it.pressed }
            if (pressed.isEmpty()) break
            if (event.changes.any { it.isConsumed }) {
                cancelled = true
                break
            }
            // A held picture only waits for the finger to leave.
            if (held) {
                event.changes.forEach { it.consume() }
                continue
            }
            if (pressed.size >= 2) {
                holdTried = true
                if (swipe == null || swipe == Swipe.PINCH) {
                    swipe = Swipe.PINCH
                    zoom *= event.calculateZoom()
                    event.changes.forEach { it.consume() }
                }
                continue
            }
            if (swipe == Swipe.PINCH) continue
            drag += pressed.first().positionChange()
            if (swipe == null && drag.getDistance() > viewConfiguration.touchSlop) {
                moved = true
                if (!edge) {
                    swipe = if (abs(drag.x) > abs(drag.y)) Swipe.SEEK else Swipe.LEVEL
                    if (swipe == Swipe.SEEK) touches().seekStart() else touches().levelStart(volume = Gestures.side(down.position.x, width) > 0)
                }
            }
            when (swipe) {
                Swipe.SEEK -> touches().seek(drag.x, width)
                Swipe.LEVEL -> touches().level(drag.y, height)
                else -> Unit
            }
            if (swipe != null) pressed.forEach { it.consume() }
        }
    } finally {
        // Also when the gesture is cancelled or the picture goes away.
        if (held) touches().holdEnd()
    }
    when (swipe) {
        Swipe.SEEK -> touches().seekEnd()
        Swipe.LEVEL -> touches().levelEnd()
        Swipe.PINCH -> touches().pinch(zoom)
        null -> if (!moved && !cancelled && !held) touches().tap(down.position.x, width)
    }
}
