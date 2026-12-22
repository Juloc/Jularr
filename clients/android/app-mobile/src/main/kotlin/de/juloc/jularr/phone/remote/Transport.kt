package de.juloc.jularr.phone.remote

import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material3.Icon
import androidx.compose.material3.Text
import androidx.compose.material3.minimumInteractiveComponentSize
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import de.juloc.jularr.R
import de.juloc.jularr.core.app.remote.TimedState
import de.juloc.jularr.phone.player.PlayerIcons
import de.juloc.jularr.phone.ui.Phone
import de.juloc.jularr.phone.ui.PhoneIcons
import de.juloc.jularr.phone.ui.phoneString

private const val SKIP_SECONDS = 10

/** Previous, ten seconds back, play or pause, ten forward, next. */
@Composable
internal fun Transport(remote: RemoteHolder, playback: TimedState) {
    val state = playback.state
    val colors = Phone.colors
    fun skip(seconds: Int) {
        val target = playback.positionAt(remote.now()) + seconds * 1000L
        val end = state.durationMs ?: Long.MAX_VALUE
        remote.send("seek", positionMs = target.coerceIn(0, end))
    }
    Row(
        Modifier.fillMaxWidth().padding(top = 20.dp),
        horizontalArrangement = Arrangement.spacedBy(16.dp, Alignment.CenterHorizontally),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Key(PlayerIcons.Next, phoneString(R.string.mobile_remote_previous), 48.dp, enabled = state.hasPrevious, mirrored = true) {
            remote.send("previous")
        }
        Key(PlayerIcons.Rewind, phoneString(R.string.mobile_player_rewind, SKIP_SECONDS), 56.dp, colors.soft, number = true) {
            skip(-SKIP_SECONDS)
        }
        Key(
            if (state.isPlaying) PlayerIcons.Pause else PhoneIcons.Play,
            phoneString(if (state.isPlaying) R.string.mobile_player_pause else R.string.mobile_player_play),
            78.dp, colors.accent, colors.onAccent, iconSize = 34.dp,
        ) { remote.send(if (state.isPlaying) "pause" else "play") }
        Key(PlayerIcons.Forward, phoneString(R.string.mobile_player_forward, SKIP_SECONDS), 56.dp, colors.soft, number = true) {
            skip(SKIP_SECONDS)
        }
        Key(PlayerIcons.Next, phoneString(R.string.mobile_player_next_episode), 48.dp, enabled = state.hasNext) {
            remote.send("next")
        }
    }
}

@Composable
private fun Key(
    icon: ImageVector,
    label: String,
    size: Dp,
    fill: Color = Color.Transparent,
    tint: Color = Phone.colors.text,
    iconSize: Dp = 26.dp,
    enabled: Boolean = true,
    mirrored: Boolean = false,
    /** The seconds inside the arc of a skip. */
    number: Boolean = false,
    onClick: () -> Unit,
) {
    Box(
        Modifier.minimumInteractiveComponentSize().size(size).alpha(if (enabled) 1f else 0.38f).clip(CircleShape).background(fill)
            .clickable(enabled = enabled, role = Role.Button, onClick = onClick)
            .semantics { contentDescription = label },
        contentAlignment = Alignment.Center,
    ) {
        Icon(
            icon, contentDescription = null, tint = tint,
            modifier = Modifier.size(iconSize).graphicsLayer { scaleX = if (mirrored) -1f else 1f },
        )
        if (number) {
            Text(SKIP_SECONDS.toString(), color = tint, fontSize = 8.sp, fontWeight = FontWeight.Bold, modifier = Modifier.padding(top = 2.dp))
        }
    }
}
