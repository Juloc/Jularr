package de.juloc.jularr.phone.remote

import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Icon
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.hapticfeedback.HapticFeedbackType
import androidx.compose.ui.platform.LocalHapticFeedback
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.min
import androidx.compose.ui.unit.sp
import de.juloc.jularr.R
import de.juloc.jularr.phone.player.PlayerIcons
import de.juloc.jularr.phone.ui.Phone
import de.juloc.jularr.phone.ui.PhoneIcons
import de.juloc.jularr.phone.ui.phoneString

private val PadSize = 316.dp

/** Steering through the TV app. In landscape the pad stands beside the buttons. [playing] is null while no player is on. */
@Composable
internal fun ControlTab(playing: Boolean?, canType: Boolean, onKey: (String) -> Unit, onType: () -> Unit) {
    BoxWithConstraints(Modifier.fillMaxSize()) {
        if (maxWidth > maxHeight) {
            val size = min(PadSize, maxHeight - 16.dp)
            Row(Modifier.fillMaxSize(), horizontalArrangement = Arrangement.SpaceEvenly, verticalAlignment = Alignment.CenterVertically) {
                PadView(size, onKey)
                Column(Modifier.verticalScroll(rememberScrollState()), horizontalAlignment = Alignment.CenterHorizontally) {
                    Hint()
                    Buttons(playing, canType, onKey, onType)
                }
            }
        } else {
            val size = min(PadSize, maxWidth - 48.dp)
            Column(
                Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(bottom = 72.dp),
                horizontalAlignment = Alignment.CenterHorizontally,
            ) {
                PadView(size, onKey, Modifier.padding(top = 44.dp))
                Hint()
                Buttons(playing, canType, onKey, onType)
            }
        }
    }
}

@Composable
private fun Hint() {
    Text(
        phoneString(R.string.mobile_remote_pad_hint), color = Phone.colors.muted, fontSize = 14.sp, textAlign = TextAlign.Center,
        modifier = Modifier.padding(start = 16.dp, end = 16.dp, top = 22.dp),
    )
}

@Composable
private fun Buttons(playing: Boolean?, canType: Boolean, onKey: (String) -> Unit, onType: () -> Unit) {
    Row(Modifier.padding(top = 34.dp), horizontalArrangement = Arrangement.spacedBy(14.dp)) {
        Round(PhoneIcons.Back, phoneString(R.string.mobile_back)) { onKey("back") }
        Round(PhoneIcons.Home, phoneString(R.string.mobile_tab_home)) { onKey("home") }
        Round(PhoneIcons.Keyboard, phoneString(R.string.mobile_remote_type), enabled = canType, onClick = onType)
        Round(
            if (playing == false) PhoneIcons.Play else PlayerIcons.Pause,
            phoneString(if (playing == false) R.string.mobile_player_play else R.string.mobile_player_pause),
            enabled = playing != null,
        ) { onKey("playPause") }
    }
}

@Composable
private fun Round(icon: ImageVector, label: String, size: Dp = 60.dp, enabled: Boolean = true, onClick: () -> Unit) {
    val haptic = LocalHapticFeedback.current
    Column(
        Modifier.widthIn(min = 72.dp).alpha(if (enabled) 1f else 0.38f).clickable(enabled = enabled, role = Role.Button) {
            haptic.performHapticFeedback(HapticFeedbackType.VirtualKey)
            onClick()
        },
        horizontalAlignment = Alignment.CenterHorizontally,
    ) {
        Box(Modifier.size(size).clip(CircleShape).background(Phone.colors.soft), contentAlignment = Alignment.Center) {
            Icon(icon, contentDescription = null, modifier = Modifier.size(24.dp))
        }
        Text(label, color = Phone.colors.muted, fontSize = 12.5.sp, maxLines = 1, modifier = Modifier.padding(top = 8.dp))
    }
}
