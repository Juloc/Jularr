package de.juloc.jularr.phone.player

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxScope
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.displayCutout
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.windowInsetsPadding
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clipToBounds
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.unit.dp
import androidx.compose.ui.zIndex
import de.juloc.jularr.phone.ui.Phone

/** The dark area with the video and everything on it. */
@Composable
internal fun PlayerPicture(
    binding: PlayerBinding,
    window: PlayerWindow,
    landscape: Boolean,
    inPip: Boolean,
    onBack: () -> Unit,
    modifier: Modifier = Modifier,
) {
    val state = binding.state
    val screen = binding.screen
    Box(modifier.background(Color.Black).clipToBounds()) {
        VideoSurface(binding.controller.player, state.videoRatio, fill = landscape && !inPip && binding.prefs.fill)
        val controlsShown = screen.controls && !screen.locked && !inPip && !state.endCard
        Subtitles(
            state.cue, binding.prefs,
            small = if (inPip) 0.5f else if (landscape) 1f else 0.75f,
            bottom = when {
                inPip -> 4.dp
                !controlsShown -> if (landscape) 40.dp else 10.dp
                !landscape -> 52.dp
                else -> if (state.neighbours.next != null) AboveNextEpisode else 118.dp
            },
        )
        if (inPip) return@Box
        val phase = state.phase
        if (phase != PlayerPhase.Running) {
            PlayerStates(binding, phase, landscape, onBack)
        } else if (screen.locked) {
            LockedOverlay(screen)
        } else {
            Running(binding, window, landscape, onBack)
        }
    }
}

@Composable
private fun BoxScope.Running(binding: PlayerBinding, window: PlayerWindow, landscape: Boolean, onBack: () -> Unit) {
    val state = binding.state
    val screen = binding.screen
    val fast = binding.controller.hold.active
    val swiping = screen.level != null || screen.skip != null || fast
    val shown = !state.endCard && screen.controls && !swiping && screen.panel != PlayerPanel.CHAPTERS
    val fade = rememberFade(shown)
    val leaving = !shown && !state.endCard && fade.present
    // Controls on their way out take no touches: the gestures lie over them for that moment.
    GestureLayer(binding, window, Modifier.fillMaxSize().zIndex(if (leaving) 1f else 0f))
    if (state.endCard) {
        EndCard(binding, compact = !landscape)
    } else if (shown || leaving) {
        Box(Modifier.fillMaxSize().graphicsLayer { alpha = fade.alpha.value }) {
            // While a side panel is open the round buttons make room for it.
            if (landscape) LandscapeControls(binding, buttons = screen.panel == null && screen.scrubMs == null, onBack)
            else PortraitControls(binding, buttons = screen.scrubMs == null)
        }
    } else if (state.buffering) {
        CenterButtons(binding, side = 46.dp, main = 44.dp, gap = 34.dp, Modifier.align(Alignment.Center))
    }
    GestureFeedback(screen, fast, compact = !landscape)
    val skip = state.skip
    if (skip != null && !state.endCard && screen.panel == null && screen.scrubMs == null) {
        val controls = screen.controls && !swiping
        Box(Modifier.fillMaxSize().zIndex(2f).windowInsetsPadding(WindowInsets.displayCutout)) {
            Chip(
                skipLabel(skip.kind), { binding.controller.seekTo(skip.endMs) },
                Modifier.align(Alignment.BottomEnd).padding(
                    end = if (landscape) 34.dp else 12.dp,
                    bottom = when {
                        landscape -> if (!controls) 31.dp else if (state.neighbours.next != null) AboveNextEpisode else 125.dp
                        else -> if (controls) 58.dp else 8.dp
                    },
                ),
                fill = Phone.colors.accent, content = Phone.colors.onAccent, height = 42.dp, padding = 20.dp,
            )
        }
    }
}
