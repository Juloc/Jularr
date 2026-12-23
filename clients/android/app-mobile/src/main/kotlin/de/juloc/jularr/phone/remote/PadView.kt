package de.juloc.jularr.phone.remote

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.gestures.awaitFirstDown
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material3.Icon
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.hapticfeedback.HapticFeedbackType
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.platform.LocalHapticFeedback
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.onClick
import androidx.compose.ui.semantics.role
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import de.juloc.jularr.R
import de.juloc.jularr.core.app.remote.KeyRepeat
import de.juloc.jularr.core.app.remote.PAD_OK_SHARE
import de.juloc.jularr.core.app.remote.PadZone
import de.juloc.jularr.core.app.remote.padZone
import de.juloc.jularr.core.app.remote.swipeZone
import de.juloc.jularr.phone.ui.Phone
import de.juloc.jularr.phone.ui.PhoneIcons
import de.juloc.jularr.phone.ui.phoneString
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch

/** A still finger counts as a press after this; a moving one is a swipe. A tap is sent when it lifts. */
private const val PRESS_MS = 70L
private val SwipeDistance = 32.dp

/** The round pad: tap a part, hold an arrow to repeat, or swipe across it. */
@Composable
internal fun PadView(size: Dp, onKey: (String) -> Unit, modifier: Modifier = Modifier) {
    val haptic = LocalHapticFeedback.current
    val press by rememberUpdatedState<(PadZone) -> Unit> {
        haptic.performHapticFeedback(HapticFeedbackType.VirtualKey)
        onKey(it.key)
    }
    val scope = rememberCoroutineScope()
    val colors = Phone.colors
    Box(
        modifier.size(size).clip(CircleShape).background(colors.surface).border(1.dp, colors.soft, CircleShape)
            .pointerInput(Unit) {
                awaitEachGesture {
                    val down = awaitFirstDown()
                    down.consume()
                    val zone = padZone(down.position.x, down.position.y, this.size.width.toFloat())
                    var pressed = false
                    var moved = false
                    val holding = scope.launch {
                        delay(PRESS_MS)
                        if (zone == null) return@launch
                        pressed = true
                        if (zone == PadZone.Ok) press(zone)
                        else KeyRepeat.run({ press(zone) }) { delay(if (it == KeyRepeat.FIRST_MS) it - PRESS_MS else it) }
                    }
                    try {
                        var swiped = false
                        while (true) {
                            val change = awaitPointerEvent().changes.firstOrNull { it.id == down.id } ?: break
                            change.consume()
                            if (!change.pressed) {
                                if (!pressed && !moved) zone?.let { press(it) }
                                break
                            }
                            if (pressed) continue
                            val way = change.position - down.position
                            if (way.getDistance() > viewConfiguration.touchSlop) {
                                moved = true
                                holding.cancel()
                            }
                            val direction = swipeZone(way.x, way.y, SwipeDistance.toPx())
                            if (!swiped && direction != null) {
                                swiped = true
                                press(direction)
                            }
                        }
                    } finally {
                        holding.cancel()
                    }
                }
            },
    ) {
        val labels = mapOf(
            PadZone.Up to (phoneString(R.string.mobile_remote_up) to Alignment.TopCenter),
            PadZone.Down to (phoneString(R.string.mobile_remote_down) to Alignment.BottomCenter),
            PadZone.Left to (phoneString(R.string.mobile_remote_left) to Alignment.CenterStart),
            PadZone.Right to (phoneString(R.string.mobile_remote_right) to Alignment.CenterEnd),
        )
        labels.forEach { (zone, place) ->
            val (label, at) = place
            Box(
                Modifier.align(at).padding(6.dp).size(56.dp).spoken(label) { press(zone) },
                contentAlignment = Alignment.Center,
            ) {
                val icon = when (zone) {
                    PadZone.Up -> PhoneIcons.Up
                    PadZone.Down -> PhoneIcons.Down
                    PadZone.Left -> PhoneIcons.Back
                    else -> PhoneIcons.Chevron
                }
                Icon(icon, contentDescription = null, modifier = Modifier.size(24.dp))
            }
        }
        Box(
            Modifier.align(Alignment.Center).size(size * PAD_OK_SHARE).clip(CircleShape).background(colors.high)
                .spoken("OK") { press(PadZone.Ok) },
            contentAlignment = Alignment.Center,
        ) {
            Text("OK", fontSize = 20.sp, fontWeight = FontWeight.Medium)
        }
    }
}

/** For a screen reader each part is a button of its own; touches are handled by the pad as a whole. */
private fun Modifier.spoken(label: String, press: () -> Unit): Modifier = semantics(mergeDescendants = true) {
    contentDescription = label
    role = Role.Button
    onClick {
        press()
        true
    }
}
