package de.juloc.jularr.phone.player

import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxScope
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.displayCutout
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.windowInsetsPadding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import de.juloc.jularr.R
import de.juloc.jularr.core.app.player.TimeText
import de.juloc.jularr.phone.ui.Phone
import de.juloc.jularr.phone.ui.PhoneIcons
import de.juloc.jularr.phone.ui.phoneString

/** The controls over the whole screen: title, the three round buttons, the bar and the row of choices. */
@Composable
internal fun LandscapeControls(binding: PlayerBinding, buttons: Boolean, onBack: () -> Unit) {
    val state = binding.state
    val screen = binding.screen
    Box(Modifier.fillMaxSize().then(with(PlayerShade) { Modifier.controlShade() }).windowInsetsPadding(WindowInsets.displayCutout)) {
        val asset = state.neighbours.current
        Row(
            Modifier.align(Alignment.TopCenter).fillMaxWidth().padding(start = 22.dp, end = 32.dp, top = 20.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            PlayerTitle(asset?.canonicalTitle.orEmpty(), unitLine(asset, name = true), onBack, Modifier.weight(1f))
            if (screen.panel == null) {
                if (screen.hasTv) {
                    RoundButton(PhoneIcons.Tv, phoneString(R.string.mobile_remote_play_on), { screen.tvSheet = true })
                }
                RoundButton(PlayerIcons.Lock, phoneString(R.string.mobile_player_lock), onClick = {
                    screen.locked = true
                    screen.lockTaps++
                })
                RoundButton(PlayerIcons.Pip, phoneString(R.string.mobile_player_pip), binding.host.pictureInPicture)
                RoundButton(PlayerIcons.Gear, phoneString(R.string.mobile_settings_title), { screen.open(PlayerPanel.SETTINGS) })
            }
        }
        if (buttons) CenterButtons(binding, side = 54.dp, main = 72.dp, gap = 52.dp, Modifier.align(Alignment.Center))
        BottomRows(binding)
    }
}

@Composable
private fun BoxScope.BottomRows(binding: PlayerBinding) {
    val state = binding.state
    val screen = binding.screen
    screen.scrubMs?.let { ScrubPreview(state.sheets, state.chapters, state.durationMs, it, Modifier.align(Alignment.BottomCenter).padding(start = 34.dp, end = 34.dp, bottom = 122.dp)) }
    TimeRow(binding, Modifier.align(Alignment.BottomCenter).padding(start = 34.dp, end = 34.dp, bottom = 84.dp))
    SeekBar(binding, 48.dp, Modifier.align(Alignment.BottomCenter).padding(start = 34.dp, end = 34.dp, bottom = 47.dp))
    Row(
        Modifier.align(Alignment.BottomCenter).fillMaxWidth().padding(start = 20.dp, end = 20.dp, bottom = 14.dp),
        horizontalArrangement = Arrangement.spacedBy(4.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        // On a narrow phone the choices scroll; the next episode stays in place.
        Row(
            Modifier.weight(1f).horizontalScroll(rememberScrollState()),
            horizontalArrangement = Arrangement.spacedBy(4.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            if (state.chapters.isNotEmpty()) {
                Chip(phoneString(R.string.mobile_player_chapters), { screen.open(PlayerPanel.CHAPTERS) }) { ChipIcon(PlayerIcons.Chapters) }
            }
            Chip(phoneString(R.string.mobile_player_audio), { screen.open(PlayerPanel.AUDIO) }) { ChipIcon(PhoneIcons.Audio) }
            Chip(phoneString(R.string.mobile_player_subtitles), { screen.open(PlayerPanel.SUBTITLES) }) { ChipIcon(PhoneIcons.Subtitles) }
            Chip(TimeText.speed(state.speed, playerLocale()), { screen.open(PlayerPanel.SPEED) }) { ChipIcon(PlayerIcons.Speed) }
            Chip(qualityText(state), { screen.open(PlayerPanel.QUALITY) }) { ChipIcon(PhoneIcons.Versions) }
        }
        if (state.neighbours.next != null) {
            Chip(phoneString(R.string.mobile_player_next_episode), { binding.controller.next() }) { ChipIcon(PlayerIcons.Next) }
        }
    }
}

/** The position and what is left; its own part, so the ticking redraws only this. */
@Composable
private fun TimeRow(binding: PlayerBinding, modifier: Modifier) {
    val state = binding.state
    val position = binding.screen.scrubMs ?: state.positionMs
    Row(modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
        Text(TimeText.time(position), color = Phone.colors.text, fontSize = 13.sp)
        if (state.durationMs > 0) Text(TimeText.remaining(position, state.durationMs), color = Color.White, fontSize = 13.sp)
    }
}
