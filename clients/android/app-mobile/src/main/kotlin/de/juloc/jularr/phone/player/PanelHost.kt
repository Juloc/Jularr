package de.juloc.jularr.phone.player

import androidx.compose.foundation.background
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.WindowInsetsSides
import androidx.compose.foundation.layout.displayCutout
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.only
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.windowInsetsPadding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.unit.dp
import androidx.compose.material3.LocalContentColor
import de.juloc.jularr.R
import de.juloc.jularr.phone.ui.BottomSheet
import de.juloc.jularr.phone.ui.Phone
import de.juloc.jularr.phone.ui.PhoneTheme
import de.juloc.jularr.phone.ui.ThemeChoice
import de.juloc.jularr.phone.ui.ThemeMode
import de.juloc.jularr.phone.ui.phoneString

/** The running picture shows through the side panel. */
private const val SHEET_ALPHA = 0.82f

/** The open panel: at the side in landscape, from the bottom in portrait. */
@Composable
internal fun PanelHost(binding: PlayerBinding, landscape: Boolean) {
    val screen = binding.screen
    val panel = screen.panel ?: return
    if (binding.state.phase != PlayerPhase.Running) return
    val dismiss = { screen.open(null) }
    if (!landscape) {
        BottomSheet(dismiss) {
            Column(Modifier.verticalScroll(rememberScrollState())) { PanelContent(binding, panel, landscape = false) }
        }
        return
    }
    PhoneTheme(ThemeChoice.look.copy(mode = ThemeMode.DARK), seeThrough = panel != PlayerPanel.CHAPTERS) {
        if (panel == PlayerPanel.CHAPTERS) ChapterOverlay(binding, dismiss) else SidePanel(dismiss) { PanelContent(binding, panel, true) }
    }
}

@Composable
private fun SidePanel(onDismiss: () -> Unit, content: @Composable ColumnScope.() -> Unit) {
    Box(Modifier.fillMaxSize().pointerInput(Unit) { detectTapGestures { onDismiss() } }) {
        Box(
            Modifier.align(Alignment.CenterEnd).fillMaxHeight()
                .clip(RoundedCornerShape(topStart = 26.dp, bottomStart = 26.dp)).background(Phone.colors.sheet.copy(alpha = SHEET_ALPHA))
                // Taps inside the panel stay in it.
                .pointerInput(Unit) { detectTapGestures { } },
        ) {
            CompositionLocalProvider(LocalContentColor provides Phone.colors.text) {
                Column(
                    // Only the cutout at this edge; the one at the far edge would leave an empty strip inside.
                    Modifier.windowInsetsPadding(WindowInsets.displayCutout.only(WindowInsetsSides.End)).width(372.dp).verticalScroll(rememberScrollState())
                        .padding(horizontal = 18.dp, vertical = 22.dp),
                    content = content,
                )
            }
        }
    }
}

/** The chapters over the whole picture, with their own way back. */
@Composable
private fun ChapterOverlay(binding: PlayerBinding, onDismiss: () -> Unit) {
    Box(
        Modifier.fillMaxSize().then(with(PlayerShade) { Modifier.controlShade() })
            .pointerInput(Unit) { detectTapGestures { onDismiss() } }
            .windowInsetsPadding(WindowInsets.displayCutout),
    ) {
        PlayerTitle(phoneString(R.string.mobile_player_chapters), "", onDismiss, Modifier.padding(start = 22.dp, top = 20.dp))
        Box(Modifier.align(Alignment.BottomStart).padding(bottom = 26.dp)) {
            ChapterStrip(binding, edge = 34.dp, textColor = Color.White, onPick = onDismiss)
        }
    }
}
