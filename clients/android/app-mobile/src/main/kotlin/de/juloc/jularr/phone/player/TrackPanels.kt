package de.juloc.jularr.phone.player

import androidx.compose.runtime.Composable
import de.juloc.jularr.R
import de.juloc.jularr.core.api.playbackextras.TvV1PlaybackTrack
import de.juloc.jularr.core.app.player.AudioSyncMath
import de.juloc.jularr.core.app.player.Tracks
import de.juloc.jularr.phone.ui.Flag
import de.juloc.jularr.phone.ui.PhoneIcons
import de.juloc.jularr.phone.ui.phoneString
import java.util.Locale

/** An offset on a row that leads to it; nothing while there is none. */
private fun shownOffset(offsetMs: Int): String? = if (offsetMs == 0) null else AudioSyncMath.offsetText(offsetMs)

@Composable
private fun TrackRow(
    track: TvV1PlaybackTrack,
    locale: Locale,
    value: String?,
    checked: Boolean,
    busy: Boolean = false,
    onClick: () -> Unit,
) {
    val language = track.language?.takeIf { it.isNotBlank() }
    val flag: (@Composable () -> Unit)? = language?.let { code -> @Composable { Flag(code) } }
    PanelRow(Tracks.languageName(track, locale), onClick, value, checked, leading = flag, busy = busy)
}

@Composable
internal fun AudioPanel(binding: PlayerBinding) {
    val state = binding.state
    val locale = playerLocale()
    Tracks.audio(state.tracks).forEach { track ->
        TrackRow(track, locale, Tracks.channelText(track.channels), track.key == state.audioKey) {
            binding.choices.audio(track.key)
        }
    }
    PanelDivider()
    val sync = state.sync.shown
    PanelRow(
        phoneString(R.string.mobile_player_sync), { binding.screen.open(PlayerPanel.SYNC) },
        value = shownOffset(sync.offsetMs), icon = PlayerIcons.Sync, opens = true,
    )
}

@Composable
internal fun SubtitlePanel(binding: PlayerBinding) {
    val state = binding.state
    val prefs = binding.prefs
    val locale = playerLocale()
    PanelRow(
        phoneString(R.string.mobile_player_off), { binding.choices.subtitle(null) },
        checked = state.subtitleKey == null, icon = PhoneIcons.Close,
    )
    Tracks.subtitles(state.tracks).forEach { track ->
        val note = if (track.isForced) phoneString(R.string.mobile_player_forced) else null
        val chosen = track.key == state.subtitleKey
        TrackRow(track, locale, note, chosen, busy = chosen && state.subtitleLoading) { binding.choices.subtitle(track.key) }
    }
    PanelDivider()
    PanelRow(
        phoneString(R.string.mobile_player_look), { binding.screen.open(PlayerPanel.STYLE) },
        value = sizeName(prefs.size) + ", " + colorName(prefs.color).lowercase(locale), icon = PlayerIcons.Appearance,
        opens = true,
    )
    PanelRow(
        phoneString(R.string.mobile_player_shift), { binding.screen.open(PlayerPanel.SHIFT) },
        value = shownOffset(state.subtitleShiftMs), icon = PlayerIcons.Sync, opens = true,
    )
}
