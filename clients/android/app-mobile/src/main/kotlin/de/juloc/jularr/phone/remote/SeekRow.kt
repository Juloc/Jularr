package de.juloc.jularr.phone.remote

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import de.juloc.jularr.core.app.player.TimeText
import de.juloc.jularr.core.app.remote.TimedState
import de.juloc.jularr.core.app.remote.chaptersOf
import de.juloc.jularr.phone.player.ChapterBar
import de.juloc.jularr.phone.player.PreviewSheets
import de.juloc.jularr.phone.player.ScrubPreview
import de.juloc.jularr.phone.ui.Phone

@Composable
internal fun ScrubAbove(previews: PreviewSheets?, playback: TimedState, scrubMs: Long?) {
    if (scrubMs == null) return
    val chapters = remember(playback.state) { chaptersOf(playback.state) }
    ScrubPreview(previews, chapters, playback.state.durationMs ?: 0, scrubMs, Modifier.padding(horizontal = 24.dp), Phone.colors.text)
}

/** The bar with the chapters and the two times below it. The TV jumps when the finger lifts. */
@Composable
internal fun SeekRow(remote: RemoteHolder, playback: TimedState, scrub: () -> Long?, onScrub: (Long?) -> Unit) {
    val state = playback.state
    val duration = state.durationMs ?: 0
    val chapters = remember(state) { chaptersOf(state) }
    val clock by rememberClock(remote, state.isPlaying)
    Column(Modifier.padding(start = 24.dp, end = 24.dp, top = 14.dp)) {
        ChapterBar(
            chapters, duration, position = { playback.positionAt(clock) }, scrub = scrub,
            onScrub = onScrub,
            onScrubEnd = {
                scrub()?.let { remote.send("seek", positionMs = it) }
                onScrub(null)
            },
            onSeek = { remote.send("seek", positionMs = it) },
            height = 32.dp, track = Phone.colors.text.copy(alpha = 0.24f), knob = Phone.colors.accent,
        )
        Times(playback, { clock }, scrub)
    }
}

/** Its own part, so the ticking redraws only this. */
@Composable
private fun Times(playback: TimedState, clock: () -> Long, scrub: () -> Long?) {
    val position = scrub() ?: playback.positionAt(clock())
    Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
        Text(TimeText.time(position), color = Phone.colors.muted, fontSize = 13.sp)
        playback.state.durationMs?.let { Text(TimeText.remaining(position, it), color = Phone.colors.muted, fontSize = 13.sp) }
    }
}
