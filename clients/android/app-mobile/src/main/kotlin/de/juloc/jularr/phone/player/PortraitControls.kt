package de.juloc.jularr.phone.player

import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import de.juloc.jularr.R
import de.juloc.jularr.core.app.player.TimeText
import de.juloc.jularr.phone.ui.PhoneIcons
import de.juloc.jularr.phone.ui.phoneString

/** The controls on the small picture above the episode list. */
@Composable
internal fun PortraitControls(binding: PlayerBinding, buttons: Boolean) {
    val screen = binding.screen
    Box(Modifier.fillMaxSize().then(with(PlayerShade) { Modifier.controlShade() })) {
        RoundButton(
            PhoneIcons.Down, phoneString(R.string.mobile_player_close), binding.host.close,
            Modifier.align(Alignment.TopStart).padding(start = 8.dp, top = 6.dp),
        )
        RoundButton(
            PlayerIcons.Gear, phoneString(R.string.mobile_settings_title), { screen.open(PlayerPanel.SETTINGS) },
            Modifier.align(Alignment.TopEnd).padding(end = 8.dp, top = 6.dp),
        )
        RoundButton(
            PlayerIcons.Pip, phoneString(R.string.mobile_player_pip), binding.host.pictureInPicture,
            Modifier.align(Alignment.TopEnd).padding(end = 56.dp, top = 6.dp),
        )
        if (screen.hasTv) {
            RoundButton(
                PhoneIcons.Tv, phoneString(R.string.mobile_remote_play_on), { screen.tvSheet = true },
                Modifier.align(Alignment.TopEnd).padding(end = 104.dp, top = 6.dp),
            )
        }
        if (buttons) CenterButtons(binding, side = 46.dp, main = 58.dp, gap = 34.dp, Modifier.align(Alignment.Center))
        screen.scrubMs?.let { ScrubPreview(binding.state.sheets, binding.state.chapters, binding.state.durationMs, it, Modifier.align(Alignment.BottomCenter).padding(start = 14.dp, end = 14.dp, bottom = 40.dp)) }
        SeekBar(binding, 32.dp, Modifier.align(Alignment.BottomCenter).padding(horizontal = 14.dp))
        if (screen.scrubMs == null) PortraitTime(binding, Modifier.align(Alignment.BottomStart).padding(start = 14.dp, bottom = 26.dp))
        RoundButton(
            PlayerIcons.FullScreen, phoneString(R.string.mobile_player_rotate),
            onClick = { binding.host.orientation.force(landscape = true) },
            modifier = Modifier.align(Alignment.BottomEnd).padding(end = 2.dp).offset(y = (-14).dp),
        )
    }
}

@Composable
private fun PortraitTime(binding: PlayerBinding, modifier: Modifier) {
    val state = binding.state
    Text(
        TimeText.time(state.positionMs) + " / " + TimeText.time(state.durationMs),
        color = Color.White, fontSize = 13.sp, modifier = modifier.fillMaxWidth(0.6f),
    )
}
