package de.juloc.jularr.tv.player

import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.requiredWidth
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material.icons.automirrored.filled.Notes
import androidx.compose.material.icons.automirrored.filled.VolumeUp
import androidx.compose.material.icons.filled.KeyboardDoubleArrowRight
import androidx.compose.material.icons.filled.Pause
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material.icons.filled.SkipNext
import androidx.compose.material.icons.filled.SkipPrevious
import androidx.compose.material.icons.filled.Subtitles
import androidx.compose.material.icons.filled.Tune
import androidx.compose.runtime.Composable
import androidx.compose.runtime.derivedStateOf
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.tv.material3.Icon
import androidx.tv.material3.Text
import de.juloc.jularr.tv.R
import de.juloc.jularr.tv.tvString

/** Back icon, title and the line under it. */
@Composable
internal fun PlayerHeader(title: String, line: String, backFocused: Boolean) {
    Box(Modifier.fillMaxWidth().height(120.dp).background(PlayerColors.TopShade)) {
        Row(
            Modifier.padding(start = PlayerDimens.Edge, end = PlayerDimens.Edge, top = PlayerDimens.TopEdge),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(PlayerDimens.HeaderGap),
        ) {
            RoundButton(Icons.AutoMirrored.Filled.ArrowBack, tvString(R.string.tv_action_back), backFocused, PlayerDimens.BackSize)
            Column {
                Text(title, color = PlayerColors.Text, fontSize = PlayerDimens.TitleSize, fontWeight = FontWeight.Medium, maxLines = 1, overflow = TextOverflow.Ellipsis)
                if (line.isNotEmpty()) {
                    Text(line, color = PlayerColors.TextSoft, fontSize = PlayerDimens.LineSize, maxLines = 1, overflow = TextOverflow.Ellipsis)
                }
            }
        }
    }
}

/** A round player control; only the focused one says what it does. */
@Composable
private fun RoundButton(icon: ImageVector, label: String, focused: Boolean, size: Dp, showLabel: Boolean = false) {
    Box(Modifier.size(size), contentAlignment = Alignment.Center) {
        Box(
            Modifier.fillMaxSize().clip(CircleShape).background(if (focused) PlayerColors.Focus else PlayerColors.Button),
            contentAlignment = Alignment.Center,
        ) {
            Icon(icon, contentDescription = label, tint = if (focused) PlayerColors.OnFocus else PlayerColors.Text, modifier = Modifier.size(size * 0.5f))
        }
        if (focused && showLabel) {
            Text(
                label,
                // Wider than the button and hung under it, so the row does not move when the remote does.
                modifier = Modifier.align(Alignment.BottomCenter).offset(y = 17.dp).requiredWidth(130.dp),
                color = PlayerColors.Text,
                fontSize = PlayerDimens.ButtonLabelSize,
                textAlign = TextAlign.Center,
                maxLines = 1,
            )
        }
    }
}

/** Previous, play and next in the centre; chapters, sound, subtitles and settings at the right. */
@Composable
internal fun PlayerButtons(row: List<PlayerFocus>, focus: PlayerFocus?, isPlaying: Boolean, modifier: Modifier = Modifier) {
    @Composable
    fun button(which: PlayerFocus, icon: ImageVector, label: String, size: Dp) =
        RoundButton(icon, label, focus == which, size, showLabel = true)

    Box(modifier.fillMaxWidth().height(PlayerDimens.PlaySize)) {
        Row(
            Modifier.align(Alignment.Center),
            horizontalArrangement = Arrangement.spacedBy(PlayerDimens.TransportGap),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            // Play stays in the middle of the screen also without a neighbour episode.
            Box(Modifier.size(PlayerDimens.SkipSize)) {
                if (PlayerFocus.PREVIOUS in row) {
                    button(PlayerFocus.PREVIOUS, Icons.Filled.SkipPrevious, tvString(R.string.tv_player_previous), PlayerDimens.SkipSize)
                }
            }
            button(
                PlayerFocus.PLAY,
                if (isPlaying) Icons.Filled.Pause else Icons.Filled.PlayArrow,
                tvString(if (isPlaying) R.string.tv_player_pause else R.string.tv_player_play),
                PlayerDimens.PlaySize,
            )
            Box(Modifier.size(PlayerDimens.SkipSize)) {
                if (PlayerFocus.NEXT in row) {
                    button(PlayerFocus.NEXT, Icons.Filled.SkipNext, tvString(R.string.tv_player_next), PlayerDimens.SkipSize)
                }
            }
        }
        Row(
            Modifier.align(Alignment.CenterEnd).padding(end = PlayerDimens.Edge),
            horizontalArrangement = Arrangement.spacedBy(PlayerDimens.ToolGap),
        ) {
            if (PlayerFocus.CHAPTERS in row) {
                button(PlayerFocus.CHAPTERS, Icons.AutoMirrored.Filled.Notes, tvString(R.string.tv_player_chapters), PlayerDimens.ToolSize)
            }
            button(PlayerFocus.AUDIO, Icons.AutoMirrored.Filled.VolumeUp, tvString(R.string.tv_player_audio), PlayerDimens.ToolSize)
            button(PlayerFocus.SUBTITLES, Icons.Filled.Subtitles, tvString(R.string.tv_player_subtitles), PlayerDimens.ToolSize)
            button(PlayerFocus.SETTINGS, Icons.Filled.Tune, tvString(R.string.tv_player_settings), PlayerDimens.ToolSize)
        }
    }
}

/**
 * The bar, split where chapters start, with the times under its ends. The position is read while drawing, so a running
 * video redraws the bar without laying the screen out again.
 */
@Composable
internal fun PlayerBar(
    position: () -> Long,
    durationMs: Long,
    chapterStarts: List<Long>,
    focused: Boolean,
    modifier: Modifier = Modifier,
) {
    Column(modifier.fillMaxWidth().padding(horizontal = PlayerDimens.Edge)) {
        Canvas(Modifier.fillMaxWidth().height(PlayerDimens.BarTouchHeight)) {
            val height = PlayerDimens.BarHeight.toPx()
            val gap = PlayerDimens.ChapterGap.toPx()
            val top = (size.height - height) / 2
            val radius = CornerRadius(height / 2)
            val played = if (durationMs > 0) (position().toFloat() / durationMs).coerceIn(0f, 1f) * size.width else 0f
            val cuts = if (durationMs > 0) {
                chapterStarts.filter { it > 0 && it < durationMs }.map { it.toFloat() / durationMs * size.width }
            } else {
                emptyList()
            }
            var from = 0f
            for (index in 0..cuts.size) {
                val to = if (index < cuts.size) cuts[index] - gap else size.width
                if (to > from) {
                    drawRoundRect(PlayerColors.Track, Offset(from, top), Size(to - from, height), radius)
                    val done = minOf(to, played) - from
                    if (done > 0) drawRoundRect(PlayerColors.Played, Offset(from, top), Size(done, height), radius)
                }
                if (index < cuts.size) from = cuts[index]
            }
            drawCircle(PlayerColors.Knob, (if (focused) PlayerDimens.KnobFocused else PlayerDimens.Knob).toPx() / 2, Offset(played, size.height / 2))
        }
        PlayerTimes(position, durationMs)
    }
}

@Composable
private fun PlayerTimes(position: () -> Long, durationMs: Long) {
    // Recomposes only when the shown second changes.
    val seconds by remember(position) { derivedStateOf { position() / 1000 } }
    Box(Modifier.fillMaxWidth().height(PlayerDimens.TimeHeight)) {
        Text(PlayerFormat.time(seconds * 1000), color = PlayerColors.TextSoft, fontSize = PlayerDimens.TimeSize)
        if (durationMs > 0) {
            Text(
                "\u2212" + PlayerFormat.time(durationMs - seconds * 1000),
                modifier = Modifier.align(Alignment.TopEnd),
                color = PlayerColors.TextSoft,
                fontSize = PlayerDimens.TimeSize,
            )
        }
    }
}

/** Picture, time and chapter above the place the knob was moved to. */
@Composable
internal fun PlayerSeekPreview(
    thumbnails: PlayerThumbnails?,
    previewMs: Long,
    durationMs: Long,
    chapterName: String?,
    modifier: Modifier = Modifier,
) {
    BoxWithConstraints(modifier.fillMaxWidth().padding(horizontal = PlayerDimens.Edge)) {
        val fraction = if (durationMs > 0) (previewMs.toFloat() / durationMs).coerceIn(0f, 1f) else 0f
        val left = (maxWidth * fraction - PlayerDimens.PreviewWidth / 2).coerceIn(0.dp, maxWidth - PlayerDimens.PreviewWidth)
        Column(Modifier.offset(x = left).width(PlayerDimens.PreviewWidth), horizontalAlignment = Alignment.CenterHorizontally) {
            if (thumbnails != null) {
                val shape = RoundedCornerShape(6.dp)
                PlayerThumbnail(
                    thumbnails,
                    previewMs,
                    Modifier.size(PlayerDimens.PreviewWidth, PlayerDimens.PreviewHeight).clip(shape).border(1.5.dp, PlayerColors.Focus, shape),
                )
            }
            Text(PlayerFormat.time(previewMs), color = PlayerColors.Text, fontSize = PlayerDimens.LineSize, modifier = Modifier.padding(top = 5.dp))
            chapterName?.let { Text(it, color = PlayerColors.TextSoft, fontSize = PlayerDimens.HeadingSize, maxLines = 1) }
        }
    }
}

/** "Intro überspringen"; it grows while the remote is on it. */
@Composable
internal fun PlayerSkipPill(text: String, focused: Boolean, modifier: Modifier = Modifier) {
    val shape = RoundedCornerShape(PlayerDimens.PillHeight / 2)
    Row(
        modifier
            .graphicsLayer {
                scaleX = if (focused) 1.08f else 1f
                scaleY = scaleX
            }
            .height(PlayerDimens.PillHeight)
            .clip(shape)
            .background(if (focused) PlayerColors.Focus else PlayerColors.Button)
            .padding(horizontal = 18.dp),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(8.dp),
    ) {
        val content = if (focused) PlayerColors.OnFocus else PlayerColors.Text
        Icon(Icons.Filled.KeyboardDoubleArrowRight, contentDescription = null, tint = content, modifier = Modifier.size(16.dp))
        Text(text, color = content, fontSize = PlayerDimens.PillTextSize, fontWeight = FontWeight.Medium)
    }
}
