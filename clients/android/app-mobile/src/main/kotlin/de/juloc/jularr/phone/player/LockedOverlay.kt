package de.juloc.jularr.phone.player

import androidx.compose.foundation.ExperimentalFoundationApi
import androidx.compose.foundation.background
import androidx.compose.foundation.combinedClickable
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import de.juloc.jularr.R
import de.juloc.jularr.phone.ui.Phone
import de.juloc.jularr.phone.ui.phoneString
import kotlinx.coroutines.delay

/** Touches do nothing; a tap shows the button that unlocks when held. */
@OptIn(ExperimentalFoundationApi::class)
@Composable
internal fun LockedOverlay(screen: PlayerScreenState) {
    var shown by remember { mutableStateOf(true) }
    LaunchedEffect(screen.lockTaps) {
        shown = true
        delay(3_000)
        shown = false
    }
    Box(Modifier.fillMaxSize().pointerInput(Unit) { detectTapGestures { screen.lockTaps++ } }) {
        if (!shown) return@Box
        val text = phoneString(R.string.mobile_player_unlock)
        Row(
            Modifier.align(Alignment.BottomCenter).padding(bottom = 30.dp).height(48.dp).clip(CircleShape)
                .background(Phone.colors.accent)
                .combinedClickable(
                    onClickLabel = text, onLongClickLabel = text, hapticFeedbackEnabled = true,
                    onClick = { screen.lockTaps++ },
                    onLongClick = {
                        screen.locked = false
                        screen.controls = true
                        screen.touched()
                    },
                )
                .padding(horizontal = 22.dp),
            horizontalArrangement = Arrangement.spacedBy(9.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            ChipIcon(PlayerIcons.Lock, Phone.colors.onAccent)
            Text(text, color = Phone.colors.onAccent, fontSize = 14.5.sp)
        }
    }
}
