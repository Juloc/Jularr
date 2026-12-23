package de.juloc.jularr.phone.player

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.padding
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.unit.dp
import de.juloc.jularr.R
import de.juloc.jularr.core.app.player.JumpSeconds
import de.juloc.jularr.core.app.player.TimeText
import de.juloc.jularr.core.app.player.Tracks
import de.juloc.jularr.phone.ui.PhoneSettings
import de.juloc.jularr.phone.ui.phoneString

/** Behind the gear: what can be set while watching, each with what it is now. */
@Composable
internal fun SettingsPanel(binding: PlayerBinding) {
    val state = binding.state
    val screen = binding.screen
    val context = LocalContext.current
    val locale = playerLocale()
    fun trackName(key: String?) = state.tracks.firstOrNull { it.key == key }?.let { Tracks.languageName(it, locale) }

    PanelRow(
        phoneString(R.string.mobile_player_quality), { screen.open(PlayerPanel.QUALITY) },
        value = qualityText(state), opens = true,
    )
    PanelRow(
        phoneString(R.string.mobile_player_tempo), { screen.open(PlayerPanel.SPEED) },
        value = TimeText.speed(state.speed, locale), opens = true,
    )
    PanelRow(phoneString(R.string.mobile_player_audio), { screen.open(PlayerPanel.AUDIO) }, value = trackName(state.audioKey), opens = true)
    PanelRow(
        phoneString(R.string.mobile_player_subtitles), { screen.open(PlayerPanel.SUBTITLES) },
        value = trackName(state.subtitleKey) ?: phoneString(R.string.mobile_player_off), opens = true,
    )
    PanelDivider()
    PanelRow(
        phoneString(R.string.mobile_player_jump_back), { screen.open(PlayerPanel.JUMP_BACK) },
        value = phoneString(R.string.mobile_player_seconds, PhoneSettings.jump.back), opens = true,
    )
    PanelRow(
        phoneString(R.string.mobile_player_jump_forward), { screen.open(PlayerPanel.JUMP_FORWARD) },
        value = phoneString(R.string.mobile_player_seconds, PhoneSettings.jump.forward), opens = true,
    )
    PanelDivider()
    PanelSwitch(phoneString(R.string.mobile_playback_swipe), PhoneSettings.swipeLevels) {
        PhoneSettings.chooseSwipeLevels(context, it)
    }
    PanelSwitch(phoneString(R.string.mobile_playback_pip), PhoneSettings.pipOnLeave) {
        PhoneSettings.choosePipOnLeave(context, it)
    }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
internal fun JumpPanel(forward: Boolean) {
    val context = LocalContext.current
    val jump = PhoneSettings.jump
    FlowRow(Modifier.padding(start = 6.dp, end = 6.dp, bottom = 6.dp), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
        JumpSeconds.CHOICES.forEach { seconds ->
            ChoiceChip(phoneString(R.string.mobile_player_seconds, seconds), seconds == if (forward) jump.forward else jump.back) {
                PhoneSettings.chooseJump(context, if (forward) jump.copy(forward = seconds) else jump.copy(back = seconds))
            }
        }
    }
}
