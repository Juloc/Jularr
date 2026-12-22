package de.juloc.jularr.phone.remote

import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.wrapContentHeight
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.clip
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import de.juloc.jularr.R
import de.juloc.jularr.core.app.remote.TimedState
import de.juloc.jularr.phone.player.PreviewSheets
import de.juloc.jularr.phone.ui.Artwork
import de.juloc.jularr.phone.ui.Phone
import de.juloc.jularr.phone.ui.Spinner
import de.juloc.jularr.phone.ui.phoneString

/** What the TV plays. [playback] is null while its player is not on. */
@Composable
internal fun PlaybackTab(remote: RemoteHolder, playback: TimedState?, previews: PreviewSheets?, onPanel: (RemotePanel) -> Unit) {
    if (playback == null) {
        Box(Modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
            if (remote.launching) Spinner(size = 34.dp)
            else Text(phoneString(R.string.mobile_remote_nothing), color = Phone.colors.muted, fontSize = 14.5.sp)
        }
        return
    }
    val picture = playback.state.workId?.let(remote.pictures::get)
    BoxWithConstraints(Modifier.fillMaxSize()) {
        if (maxWidth > maxHeight) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Artwork(picture, null, Modifier.weight(1f).padding(24.dp).aspectRatio(16f / 9f).clip(RoundedCornerShape(18.dp)))
                Column(Modifier.weight(1f).verticalScroll(rememberScrollState())) {
                    Controls(remote, playback, previews, onPanel)
                }
            }
        } else {
            Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState())) {
                Artwork(
                    picture, null,
                    Modifier.padding(start = 24.dp, end = 24.dp, top = 26.dp).fillMaxWidth().height(205.dp)
                        .clip(RoundedCornerShape(18.dp)),
                )
                Controls(remote, playback, previews, onPanel)
            }
        }
    }
}

@Composable
private fun Controls(remote: RemoteHolder, playback: TimedState, previews: PreviewSheets?, onPanel: (RemotePanel) -> Unit) {
    val state = playback.state
    var scrub by remember(state.mediaAssetId) { mutableStateOf<Long?>(null) }
    Column(Modifier.fillMaxWidth().padding(bottom = 72.dp)) {
        // While seeking the preview stands here instead of the title.
        Column(Modifier.padding(start = 24.dp, end = 24.dp, top = 22.dp).alpha(if (scrub == null) 1f else 0f)) {
            Text(state.title.orEmpty(), fontSize = 21.sp, lineHeight = 26.sp, fontWeight = FontWeight.Medium)
            state.subtitle?.let { Text(it, color = Phone.colors.meta, fontSize = 14.5.sp, modifier = Modifier.padding(top = 5.dp)) }
        }
        // Takes no room: the preview stands above the bar, over the title.
        Box(Modifier.fillMaxWidth().height(0.dp).wrapContentHeight(Alignment.Bottom, unbounded = true)) {
            ScrubAbove(previews, playback, scrub)
        }
        SeekRow(remote, playback, scrub = { scrub }, onScrub = { scrub = it })
        Transport(remote, playback)
        ChoiceChips(state, onPanel)
    }
}
