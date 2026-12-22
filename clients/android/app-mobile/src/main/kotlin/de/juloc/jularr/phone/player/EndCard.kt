package de.juloc.jularr.phone.player

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.displayCutout
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.windowInsetsPadding
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import de.juloc.jularr.R
import de.juloc.jularr.phone.ui.Phone
import de.juloc.jularr.phone.ui.PhoneIcons
import de.juloc.jularr.phone.ui.phoneString

/** The next episode at the end of this one, with a countdown when it starts by itself. */
@Composable
internal fun EndCard(binding: PlayerBinding, compact: Boolean) {
    val state = binding.state
    val next = state.neighbours.next ?: return
    val edge = if (compact) 14.dp else 34.dp
    Box(Modifier.fillMaxSize().then(with(PlayerShade) { Modifier.controlShade() }).windowInsetsPadding(WindowInsets.displayCutout)) {
        if (compact) {
            RoundButton(
                PhoneIcons.Down, phoneString(R.string.mobile_player_close), binding.host.close,
                Modifier.align(Alignment.TopStart).padding(start = 8.dp, top = 6.dp),
            )
        }
        Column(Modifier.align(Alignment.BottomEnd).padding(end = edge, bottom = edge - 4.dp, start = edge), horizontalAlignment = Alignment.Start) {
            val seconds = state.countdown
            Text(
                if (seconds != null) phoneString(R.string.mobile_player_next_in, seconds) else phoneString(R.string.mobile_player_next_episode),
                color = Phone.colors.meta, fontSize = 14.sp,
            )
            Text(
                episodeName(next), color = Color.White, fontSize = if (compact) 17.sp else 21.sp, fontWeight = FontWeight.Medium,
                maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.padding(top = 3.dp),
            )
            Row(Modifier.padding(top = 10.dp), horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                Chip(
                    phoneString(R.string.mobile_player_play_now), { binding.controller.next(completed = true) },
                    fill = Phone.colors.accent, content = Phone.colors.onAccent, height = 42.dp, padding = 20.dp,
                ) { ChipIcon(PhoneIcons.Play, Phone.colors.onAccent) }
                Chip(
                    phoneString(R.string.mobile_player_watch_credits), binding.controller::watchCredits,
                    fill = PlayerShade.Quiet, height = 42.dp, padding = 20.dp,
                )
            }
        }
    }
}
