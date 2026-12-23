package de.juloc.jularr.phone.remote

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import de.juloc.jularr.R
import de.juloc.jularr.core.api.remote.RemoteStateV1
import de.juloc.jularr.core.app.remote.chaptersOf
import de.juloc.jularr.phone.player.Chip
import de.juloc.jularr.phone.player.ChipIcon
import de.juloc.jularr.phone.player.PlayerIcons
import de.juloc.jularr.phone.ui.Flag
import de.juloc.jularr.phone.ui.Phone
import de.juloc.jularr.phone.ui.PhoneIcons
import de.juloc.jularr.phone.ui.phoneString

/** Sound, subtitles and chapters; a list with nothing to choose is left out. */
@Composable
internal fun ChoiceChips(state: RemoteStateV1, onPanel: (RemotePanel) -> Unit) {
    val soft = Phone.colors.soft
    Row(
        Modifier.fillMaxWidth().padding(start = 16.dp, end = 16.dp, top = 30.dp),
        horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.CenterHorizontally),
    ) {
        if (state.audioTracks.size > 1) {
            val language = state.audioTracks.firstOrNull { it.isSelected }?.language
            Chip(phoneString(R.string.mobile_player_audio), { onPanel(RemotePanel.Audio) }, fill = soft) {
                if (language != null) Flag(language) else ChipIcon(PhoneIcons.Audio)
            }
        }
        if (state.subtitleTracks.isNotEmpty()) {
            val language = state.subtitleTracks.firstOrNull { it.isSelected }?.language
            Chip(phoneString(R.string.mobile_player_subtitles), { onPanel(RemotePanel.Subtitles) }, fill = soft) {
                if (language != null) Flag(language) else ChipIcon(PhoneIcons.Subtitles)
            }
        }
        if (chaptersOf(state).size > 1) {
            Chip(phoneString(R.string.mobile_player_chapters), { onPanel(RemotePanel.Chapters) }, fill = soft) {
                ChipIcon(PlayerIcons.Chapters)
            }
        }
    }
}
