package de.juloc.jularr.phone.player

import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import de.juloc.jularr.R
import de.juloc.jularr.phone.ui.ToastLine
import de.juloc.jularr.phone.ui.phoneString
import kotlinx.coroutines.delay

private const val NOTICE_MS = 4_000L

/** Says for a moment that the chosen subtitle did not load; the app keeps trying by itself. */
@Composable
internal fun SubtitleNotice(state: PlayerState) {
    if (!state.subtitleFailed) return
    LaunchedEffect(state) {
        delay(NOTICE_MS)
        state.subtitleFailed = false
    }
    Box(Modifier.fillMaxSize()) {
        ToastLine(
            phoneString(R.string.mobile_player_subtitles_failed),
            // At the start side: across, the panel with the choices stands at the end.
            Modifier.align(Alignment.BottomStart).navigationBarsPadding().padding(bottom = 64.dp),
        )
    }
}
