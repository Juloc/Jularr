package de.juloc.jularr.tv.player

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.tv.material3.Icon
import androidx.tv.material3.Text
import de.juloc.jularr.tv.R
import de.juloc.jularr.tv.tvString

/** The next episode at the end of this one; [seconds] is null when it does not start by itself. */
@Composable
internal fun PlayerEndCard(
    episode: String,
    seconds: Int?,
    totalSeconds: Int,
    thumbnails: PlayerThumbnails?,
    focused: EndCardButton,
) {
    Box(Modifier.fillMaxSize().background(PlayerColors.EndShade), contentAlignment = Alignment.CenterEnd) {
        Column(Modifier.padding(end = PlayerDimens.Edge).width(PlayerDimens.CardWidth), verticalArrangement = Arrangement.spacedBy(10.dp)) {
            Text(
                if (seconds != null) tvString(R.string.tv_player_next_in, seconds.toString()) else tvString(R.string.tv_player_next),
                color = PlayerColors.Text,
                fontSize = PlayerDimens.PillTextSize,
            )
            if (thumbnails != null) {
                // A quarter into the episode: far enough past the opening, not far enough to give the end away.
                val at = thumbnails.trickplay.frames.toLong() / 4 * thumbnails.trickplay.intervalSeconds * 1000
                PlayerThumbnail(thumbnails, at, Modifier.size(PlayerDimens.CardWidth, PlayerDimens.CardImageHeight).clip(RoundedCornerShape(8.dp)))
            }
            if (seconds != null) {
                Box(Modifier.fillMaxWidth().height(3.dp).clip(RoundedCornerShape(2.dp)).background(PlayerColors.Track)) {
                    val done = (totalSeconds - seconds).toFloat() / totalSeconds
                    Box(Modifier.fillMaxWidth(done.coerceIn(0f, 1f)).height(3.dp).background(PlayerColors.Played))
                }
            }
            Text(episode, color = PlayerColors.Text, fontSize = PlayerDimens.PillTextSize, maxLines = 1, overflow = TextOverflow.Ellipsis)
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                CardButton(Icons.Filled.PlayArrow, tvString(R.string.tv_player_play_now), focused == EndCardButton.PLAY_NEXT)
                CardButton(Icons.Filled.Close, tvString(R.string.tv_player_watch_credits), focused == EndCardButton.WATCH_CREDITS)
            }
        }
    }
}

@Composable
private fun CardButton(icon: ImageVector, text: String, focused: Boolean) {
    val content = if (focused) PlayerColors.OnFocus else PlayerColors.Text
    Row(
        Modifier.height(PlayerDimens.PillHeight).clip(RoundedCornerShape(PlayerDimens.PillHeight / 2))
            .background(if (focused) PlayerColors.Focus else PlayerColors.Button)
            .padding(horizontal = 14.dp),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(6.dp),
    ) {
        Icon(icon, contentDescription = null, tint = content, modifier = Modifier.size(15.dp))
        Text(text, color = content, fontSize = PlayerDimens.PillTextSize, fontWeight = FontWeight.Medium, maxLines = 1)
    }
}
