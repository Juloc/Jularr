package de.juloc.jularr.phone.player

import androidx.compose.foundation.Canvas
import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.gestures.awaitFirstDown
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.semantics.ProgressBarRangeInfo
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.progressBarRangeInfo
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.semantics.setProgress
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import de.juloc.jularr.R
import de.juloc.jularr.core.app.player.Chapters
import de.juloc.jularr.phone.ui.Phone
import de.juloc.jularr.phone.ui.phoneString

/**
 * The bar, cut at the chapters, with its knob. Touching it previews the place, lifting the finger goes there. The position is
 * read while drawing only, so a running video redraws the bar and nothing else.
 */
@Composable
internal fun SeekBar(binding: PlayerBinding, height: Dp, modifier: Modifier = Modifier) {
    val state = binding.state
    val screen = binding.screen
    val label = phoneString(R.string.mobile_player_seek)
    val played = Phone.colors.accent
    val segments = remember(state.chapters, state.durationMs) { Chapters.barSegments(state.chapters, state.durationMs) }
    val current by rememberUpdatedState(binding)
    Canvas(
        modifier.fillMaxWidth().height(height)
            .semantics {
                contentDescription = label
                val duration = current.state.durationMs.coerceAtLeast(1)
                progressBarRangeInfo = ProgressBarRangeInfo(current.state.positionMs.toFloat() / duration, 0f..1f)
                setProgress { fraction ->
                    current.controller.seekTo((fraction * current.state.durationMs).toLong())
                    true
                }
            }
            .pointerInput(Unit) {
                awaitEachGesture {
                    fun at(x: Float) = (x / size.width * current.state.durationMs).toLong().coerceIn(0, current.state.durationMs)
                    val down = awaitFirstDown()
                    down.consume()
                    current.screen.scrubMs = at(down.position.x)
                    while (true) {
                        val change = awaitPointerEvent().changes.firstOrNull { it.id == down.id } ?: break
                        change.consume()
                        if (!change.pressed) break
                        current.screen.scrubMs = at(change.position.x)
                    }
                    current.screen.scrubMs?.let(current.controller::seekTo)
                    current.screen.scrubMs = null
                    current.screen.touched()
                }
            },
    ) {
        val duration = state.durationMs
        val fraction = if (duration > 0) ((screen.scrubMs ?: state.positionMs).toFloat() / duration).coerceIn(0f, 1f) else 0f
        val bar = 4.dp.toPx()
        val gap = 3.dp.toPx()
        val top = (size.height - bar) / 2
        val round = CornerRadius(bar / 2)
        segments.forEach { segment ->
            val left = segment.start * size.width + if (segment.start > 0f) gap / 2 else 0f
            val right = segment.end * size.width - if (segment.end < 1f) gap / 2 else 0f
            if (right <= left) return@forEach
            drawRoundRect(PlayerShade.Track, Offset(left, top), Size(right - left, bar), round)
            val filled = minOf(right, fraction * size.width)
            if (filled > left) drawRoundRect(played, Offset(left, top), Size(filled - left, bar), round)
        }
        drawCircle(Color.White, 8.dp.toPx(), Offset(fraction * size.width, size.height / 2))
    }
}
