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
import de.juloc.jularr.core.api.playbackextras.TvV1PlaybackChapter
import de.juloc.jularr.core.app.player.Chapters
import de.juloc.jularr.phone.ui.Phone
import de.juloc.jularr.phone.ui.phoneString

/** The player's seek bar: touching it previews the place, lifting the finger goes there. */
@Composable
internal fun SeekBar(binding: PlayerBinding, height: Dp, modifier: Modifier = Modifier) {
    val state = binding.state
    val screen = binding.screen
    ChapterBar(
        state.chapters, state.durationMs, position = { state.positionMs }, scrub = { screen.scrubMs },
        onScrub = { screen.scrubMs = it },
        onScrubEnd = {
            screen.scrubMs?.let(binding.controller::seekTo)
            screen.scrubMs = null
            screen.touched()
        },
        onSeek = binding.controller::seekTo, height = height, modifier = modifier,
    )
}

/** A bar cut at the chapters, with its knob. The position is read while drawing only, so a running video redraws the bar alone. */
@Composable
internal fun ChapterBar(
    chapters: List<TvV1PlaybackChapter>,
    durationMs: Long,
    position: () -> Long,
    scrub: () -> Long?,
    onScrub: (Long) -> Unit,
    onScrubEnd: () -> Unit,
    onSeek: (Long) -> Unit,
    height: Dp,
    modifier: Modifier = Modifier,
    /** White over a video; a bar on the page takes the page's colours. */
    track: Color = PlayerShade.Track,
    knob: Color = Color.White,
) {
    val label = phoneString(R.string.mobile_player_seek)
    val played = Phone.colors.accent
    val segments = remember(chapters, durationMs) { Chapters.barSegments(chapters, durationMs) }
    val duration by rememberUpdatedState(durationMs)
    val moved by rememberUpdatedState(onScrub)
    val released by rememberUpdatedState(onScrubEnd)
    val seek by rememberUpdatedState(onSeek)
    Canvas(
        modifier.fillMaxWidth().height(height)
            .semantics {
                contentDescription = label
                progressBarRangeInfo = ProgressBarRangeInfo(position().toFloat() / duration.coerceAtLeast(1), 0f..1f)
                setProgress { fraction ->
                    seek((fraction * duration).toLong())
                    true
                }
            }
            .pointerInput(Unit) {
                awaitEachGesture {
                    fun at(x: Float) = (x / size.width * duration).toLong().coerceIn(0, duration.coerceAtLeast(0))
                    val down = awaitFirstDown()
                    down.consume()
                    moved(at(down.position.x))
                    while (true) {
                        val change = awaitPointerEvent().changes.firstOrNull { it.id == down.id } ?: break
                        change.consume()
                        if (!change.pressed) break
                        moved(at(change.position.x))
                    }
                    released()
                }
            },
    ) {
        val fraction = if (durationMs > 0) ((scrub() ?: position()).toFloat() / durationMs).coerceIn(0f, 1f) else 0f
        val bar = 4.dp.toPx()
        val gap = 3.dp.toPx()
        val top = (size.height - bar) / 2
        val round = CornerRadius(bar / 2)
        segments.forEach { segment ->
            val left = segment.start * size.width + if (segment.start > 0f) gap / 2 else 0f
            val right = segment.end * size.width - if (segment.end < 1f) gap / 2 else 0f
            if (right <= left) return@forEach
            drawRoundRect(track, Offset(left, top), Size(right - left, bar), round)
            val filled = minOf(right, fraction * size.width)
            if (filled > left) drawRoundRect(played, Offset(left, top), Size(filled - left, bar), round)
        }
        drawCircle(knob, 8.dp.toPx(), Offset(fraction * size.width, size.height / 2))
    }
}
