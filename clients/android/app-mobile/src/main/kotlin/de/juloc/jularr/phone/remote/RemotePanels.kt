package de.juloc.jularr.phone.remote

import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import de.juloc.jularr.R
import de.juloc.jularr.core.api.remote.RemoteTrackV1
import de.juloc.jularr.core.app.remote.TimedState
import de.juloc.jularr.core.app.remote.chaptersOf
import de.juloc.jularr.phone.player.ChapterCards
import de.juloc.jularr.phone.player.PanelRow
import de.juloc.jularr.phone.player.PanelTitle
import de.juloc.jularr.phone.player.PreviewSheets
import de.juloc.jularr.phone.ui.BottomSheet
import de.juloc.jularr.phone.ui.Flag
import de.juloc.jularr.phone.ui.Phone
import de.juloc.jularr.phone.ui.PhoneIcons
import de.juloc.jularr.phone.ui.phoneString

internal enum class RemotePanel { Audio, Subtitles, Chapters }

@Composable
internal fun RemotePanelSheet(
    remote: RemoteHolder,
    panel: RemotePanel,
    playback: TimedState,
    previews: PreviewSheets?,
    onDismiss: () -> Unit,
) {
    val state = playback.state
    BottomSheet(onDismiss) {
        Column(Modifier.verticalScroll(rememberScrollState())) {
            PanelTitle(
                phoneString(
                    when (panel) {
                        RemotePanel.Audio -> R.string.mobile_player_audio
                        RemotePanel.Subtitles -> R.string.mobile_player_subtitles
                        RemotePanel.Chapters -> R.string.mobile_player_chapters
                    },
                ),
            )
            when (panel) {
                RemotePanel.Audio -> state.audioTracks.forEach { track ->
                    TrackChoice(track) {
                        remote.send("audio", trackKey = track.key)
                        onDismiss()
                    }
                }
                RemotePanel.Subtitles -> {
                    PanelRow(
                        phoneString(R.string.mobile_player_off),
                        {
                            remote.send("subtitle")
                            onDismiss()
                        },
                        checked = state.subtitleTracks.none { it.isSelected }, icon = PhoneIcons.Close,
                    )
                    state.subtitleTracks.forEach { track ->
                        TrackChoice(track) {
                            remote.send("subtitle", trackKey = track.key)
                            onDismiss()
                        }
                    }
                }
                RemotePanel.Chapters -> {
                    val chapters = remember(state) { chaptersOf(state) }
                    val clock by rememberClock(remote, state.isPlaying)
                    ChapterCards(chapters, previews, { playback.positionAt(clock) }, 4.dp, Phone.colors.text) {
                        remote.send("seek", positionMs = it)
                        onDismiss()
                    }
                }
            }
        }
    }
}

@Composable
private fun TrackChoice(track: RemoteTrackV1, onClick: () -> Unit) {
    val language = track.language
    val flag: (@Composable () -> Unit)? = language?.let { code -> @Composable { Flag(code) } }
    PanelRow(track.name, onClick, checked = track.isSelected, leading = flag)
}
