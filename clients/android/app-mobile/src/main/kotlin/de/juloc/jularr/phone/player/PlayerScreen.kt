package de.juloc.jularr.phone.player

import android.content.res.Configuration
import androidx.activity.compose.BackHandler
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.remember
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.ui.platform.LocalContext
import de.juloc.jularr.phone.remote.RemoteNotice
import de.juloc.jularr.phone.remote.PlayerRemote
import de.juloc.jularr.phone.ui.Phone
import de.juloc.jularr.phone.ui.PhoneTheme
import de.juloc.jularr.phone.ui.ThemeChoice
import de.juloc.jularr.phone.ui.ThemeMode
import kotlinx.coroutines.delay

private const val CONTROLS_MS = 3_500L

/** Portrait: the video on top and the episodes below. Landscape and picture in picture: the video alone. */
@Composable
internal fun PlayerScreen(
    model: PlayerViewModel,
    controller: PlayerController,
    window: PlayerWindow,
    inPip: Boolean,
    host: PlayerHost,
) {
    val context = LocalContext.current
    val choices = model.choices ?: return
    val prefs = remember { PlayerPrefs(context.applicationContext) }
    val binding = PlayerBinding(controller, choices, model.screen, prefs, host)
    val screen = model.screen
    val state = binding.state
    val landscape = LocalConfiguration.current.orientation == Configuration.ORIENTATION_LANDSCAPE

    LaunchedEffect(landscape, inPip) { window.immersive(landscape && !inPip) }
    // Gone with the landscape: the lock belongs to it.
    LaunchedEffect(landscape) { if (!landscape) screen.locked = false }
    LaunchedEffect(screen.controls, screen.panel, state.playing, screen.touches, screen.scrubMs == null) {
        if (screen.controls && state.playing && screen.panel == null && screen.scrubMs == null) {
            delay(CONTROLS_MS)
            screen.controls = false
        }
    }

    fun back() {
        when {
            screen.locked -> screen.lockTaps++
            screen.panel != null -> screen.open(null)
            landscape && host.orientation.forcedLandscape -> host.orientation.force(landscape = false)
            else -> host.close()
        }
    }
    BackHandler(onBack = ::back)
    PlayerRemote(binding)

    Box(Modifier.fillMaxSize().background(if (landscape || inPip) Color.Black else Phone.colors.background)) {
        Column(Modifier.fillMaxSize()) {
            val alone = landscape || inPip
            val picture = if (alone) {
                Modifier.weight(1f).fillMaxWidth()
            } else {
                Modifier.background(Color.Black).statusBarsPadding().fillMaxWidth().aspectRatio(16f / 9f)
            }
            // The picture is dark in every theme.
            PhoneTheme(ThemeChoice.look.copy(mode = ThemeMode.DARK)) {
                PlayerPicture(binding, window, landscape, inPip, ::back, picture)
            }
            if (!alone) PortraitPage(binding, Modifier.weight(1f).fillMaxWidth())
        }
        if (!inPip) {
            PanelHost(binding, landscape)
            SubtitleNotice(binding.state)
            RemoteNotice(controller.account.remote)
        }
    }
}
