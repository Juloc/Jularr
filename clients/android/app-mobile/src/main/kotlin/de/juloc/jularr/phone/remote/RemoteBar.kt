package de.juloc.jularr.phone.remote

import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Icon
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.State
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.produceState
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.drawWithContent
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import de.juloc.jularr.R
import de.juloc.jularr.phone.player.PlayerIcons
import de.juloc.jularr.phone.player.RoundButton
import de.juloc.jularr.phone.ui.Artwork
import de.juloc.jularr.phone.ui.Phone
import de.juloc.jularr.phone.ui.PhoneIcons
import de.juloc.jularr.phone.ui.phoneString
import de.juloc.jularr.phone.ui.sideBarsPadding
import kotlinx.coroutines.delay

private const val TICK_MS = 500L

/** A clock that moves only while a TV plays. Read it where the position is drawn. */
@Composable
internal fun rememberClock(remote: RemoteHolder, running: Boolean): State<Long> = produceState(remote.now(), running) {
    value = remote.now()
    while (running) {
        delay(TICK_MS)
        value = remote.now()
    }
}

/** Above the tab bar while a TV plays or is paused in its player. A tap opens the remote. */
@Composable
internal fun RemoteBar(remote: RemoteHolder) {
    val session by remote.session.collectAsState()
    val tv = session.bar ?: return
    val timed = session.playback ?: return
    val state = timed.state
    val clock by rememberClock(remote, state.isPlaying)
    val line = Phone.colors.text
    val open = phoneString(R.string.mobile_remote_open)
    Row(
        Modifier.sideBarsPadding().padding(horizontal = 8.dp, vertical = 6.dp).fillMaxWidth().height(64.dp)
            .clip(RoundedCornerShape(16.dp)).background(Phone.colors.high)
            .drawWithContent {
                drawContent()
                val duration = state.durationMs ?: return@drawWithContent
                if (duration <= 0) return@drawWithContent
                val done = (timed.positionAt(clock).toFloat() / duration).coerceIn(0f, 1f)
                val height = 2.5.dp.toPx()
                drawRect(line, Offset(0f, size.height - height), Size(size.width * done, height))
            }
            .clickable(onClickLabel = open, role = Role.Button) { remote.openPage(tv.id) }
            .padding(start = 8.dp, end = 6.dp),
        horizontalArrangement = Arrangement.spacedBy(12.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Artwork(state.workId?.let(remote.pictures::get), null, Modifier.size(78.dp, 46.dp).clip(RoundedCornerShape(9.dp)))
        Column(Modifier.weight(1f)) {
            Text(state.title.orEmpty(), fontSize = 14.sp, fontWeight = FontWeight.Medium, maxLines = 1, overflow = TextOverflow.Ellipsis)
            Row(Modifier.padding(top = 3.dp), horizontalArrangement = Arrangement.spacedBy(5.dp), verticalAlignment = Alignment.CenterVertically) {
                Icon(PhoneIcons.Tv, contentDescription = null, tint = Phone.colors.muted, modifier = Modifier.size(15.dp))
                Text(tv.name, color = Phone.colors.muted, fontSize = 12.5.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
            }
        }
        RoundButton(
            if (state.isPlaying) PlayerIcons.Pause else PhoneIcons.Play,
            phoneString(if (state.isPlaying) R.string.mobile_player_pause else R.string.mobile_player_play),
            { remote.send(if (state.isPlaying) "pause" else "play") },
            tint = Phone.colors.text,
        )
    }
}
