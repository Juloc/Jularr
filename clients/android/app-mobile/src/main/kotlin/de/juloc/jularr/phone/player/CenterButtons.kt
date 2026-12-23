package de.juloc.jularr.phone.player

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Row
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import de.juloc.jularr.R
import de.juloc.jularr.phone.ui.Phone
import de.juloc.jularr.phone.ui.PhoneIcons
import de.juloc.jularr.phone.ui.PhoneSettings
import de.juloc.jularr.phone.ui.Spinner
import de.juloc.jularr.phone.ui.phoneString

/** Back, play or pause, forward; a waiting video shows the spinner in the middle. */
@Composable
internal fun CenterButtons(binding: PlayerBinding, side: Dp, main: Dp, gap: Dp, modifier: Modifier = Modifier) {
    val state = binding.state
    Row(modifier, horizontalArrangement = Arrangement.spacedBy(gap), verticalAlignment = Alignment.CenterVertically) {
        SkipButton(forward = false, side) { binding.use { binding.controller.seekBy(-PhoneSettings.backMs) } }
        if (state.buffering) {
            Spinner(size = main, color = Phone.colors.text)
        } else {
            RoundButton(
                if (state.playing) PlayerIcons.Pause else PhoneIcons.Play,
                phoneString(if (state.playing) R.string.mobile_player_pause else R.string.mobile_player_play),
                onClick = { binding.use(binding.controller::togglePlayback) },
                size = main, iconSize = main * 0.44f, fill = Phone.colors.accent, tint = Phone.colors.onAccent,
            )
        }
        SkipButton(forward = true, side) { binding.use { binding.controller.seekBy(PhoneSettings.forwardMs) } }
    }
}
