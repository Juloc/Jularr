package de.juloc.jularr.phone.player

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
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
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import de.juloc.jularr.R
import de.juloc.jularr.phone.ui.MessageState
import de.juloc.jularr.phone.ui.Phone
import de.juloc.jularr.phone.ui.PhoneIcons
import de.juloc.jularr.phone.ui.Spinner
import de.juloc.jularr.phone.ui.phoneString

/** Waiting for the server, or failed with a way to try again; the title stays at the top. */
@Composable
internal fun PlayerStates(binding: PlayerBinding, phase: PlayerPhase, landscape: Boolean, onBack: () -> Unit) {
    val asset = binding.state.neighbours.current
    Box(Modifier.fillMaxSize().background(Color.Black).windowInsetsPadding(WindowInsets.displayCutout)) {
        when (phase) {
            is PlayerPhase.Failed -> MessageState(
                phoneString(R.string.mobile_player_error_title),
                Modifier.padding(top = if (landscape) 24.dp else 0.dp),
                icon = if (landscape) PhoneIcons.Error else null,
                text = phoneString(
                    when (phase.error) {
                        PlayerError.OFFLINE -> R.string.mobile_player_error_offline
                        PlayerError.STORAGE -> R.string.mobile_player_error_storage
                        PlayerError.MISSING -> R.string.mobile_player_error_missing
                        PlayerError.OTHER -> R.string.mobile_player_error_other
                    },
                ),
                action = phoneString(R.string.mobile_state_retry),
                onAction = binding.controller::retry,
            )
            is PlayerPhase.Loading -> Column(
                Modifier.align(Alignment.Center),
                horizontalAlignment = Alignment.CenterHorizontally,
                verticalArrangement = Arrangement.spacedBy(14.dp),
            ) {
                Spinner(size = 44.dp, color = Color.White)
                phase.waking?.let { (attempt, maximum) ->
                    Text(phoneString(R.string.mobile_player_waking, attempt, maximum), color = Phone.colors.muted, fontSize = 14.sp)
                }
            }
            PlayerPhase.Running -> Unit
        }
        if (landscape) {
            PlayerTitle(
                asset?.canonicalTitle.orEmpty(), unitLine(asset, name = phase !is PlayerPhase.Failed), onBack,
                Modifier.align(Alignment.TopStart).padding(start = 22.dp, top = 20.dp),
            )
        } else {
            RoundButton(
                PhoneIcons.Down, phoneString(R.string.mobile_player_close), binding.host.close,
                Modifier.align(Alignment.TopStart).padding(start = 8.dp, top = 6.dp),
            )
        }
    }
}
