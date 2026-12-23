package de.juloc.jularr.phone.player

import android.content.res.Configuration
import android.os.SystemClock
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.systemGestures
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.ui.Modifier
import androidx.compose.ui.hapticfeedback.HapticFeedback
import androidx.compose.ui.hapticfeedback.HapticFeedbackType
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.platform.LocalHapticFeedback
import androidx.compose.ui.platform.LocalLayoutDirection
import androidx.compose.ui.unit.dp
import de.juloc.jularr.core.app.player.Gestures
import de.juloc.jularr.core.app.player.PictureTap
import de.juloc.jularr.core.app.player.PictureTaps
import de.juloc.jularr.phone.ui.PhoneSettings
import kotlinx.coroutines.delay

/** Turns the touches into actions: tap, double tap, hold, swipes and pinch. */
private class Touches(
    private val binding: PlayerBinding,
    private val window: PlayerWindow,
    private val haptic: HapticFeedback,
    /** The least travel of a swipe for brightness or volume, in pixels. */
    private val minimumTravel: Float,
) : PictureTouches {
    private val taps = PictureTaps(PhoneSettings::jumpMs)
    private var startMs = 0L
    /** Where the running level swipe stands, and the finger's last height. */
    private var place = 0f
    private var lastY = 0f

    override fun tap(x: Float, width: Float) {
        val tap = taps.tap(Gestures.tapSide(x, width), SystemClock.uptimeMillis())
        if (tap is PictureTap.Jump) {
            // The first tap of a jump has toggled the controls: they go again.
            binding.screen.controls = false
            binding.controller.seekBy(tap.side * PhoneSettings.jumpMs(tap.side))
            binding.screen.skip = SkipFlash(tap.side, tap.totalMs)
        } else {
            binding.screen.controls = !binding.screen.controls
        }
    }

    override fun holdStart(): Boolean =
        binding.controller.hold.start().also { if (it) haptic.performHapticFeedback(HapticFeedbackType.LongPress) }

    override fun holdEnd() = binding.controller.hold.end()

    override fun seekStart() {
        startMs = binding.state.positionMs
        binding.screen.controls = true
    }

    override fun seek(dragX: Float, width: Float) {
        binding.screen.scrubMs = Gestures.seekTarget(startMs, dragX, width, binding.state.durationMs)
    }

    override fun seekEnd() {
        binding.screen.scrubMs?.let(binding.controller::seekTo)
        binding.screen.scrubMs = null
        binding.screen.touched()
    }

    override fun levelStart(volume: Boolean) {
        if (!PhoneSettings.swipeLevels) return
        place = if (volume) window.volume() else window.brightness()
        lastY = 0f
        binding.screen.level = LevelSwipe(volume, place)
    }

    override fun level(dragY: Float, height: Float) {
        val swipe = binding.screen.level ?: return
        val floor = if (swipe.volume) 0f else -Gestures.AUTOMATIC_SHARE
        place = Gestures.levelMove(place, dragY - lastY, Gestures.levelTravel(height, minimumTravel), floor)
        lastY = dragY
        val value = if (swipe.volume) place else Gestures.brightnessLevel(place)
        if (swipe.volume) window.setVolume(place) else window.setBrightness(value)
        binding.screen.level = swipe.copy(level = value)
    }

    override fun levelEnd() {
        binding.screen.level = null
    }

    override fun pinch(zoom: Float) = binding.prefs.chooseFill(Gestures.fillAfterPinch(zoom, binding.prefs.fill))
}

/** Lies under the controls, so their buttons come first. */
@Composable
internal fun GestureLayer(binding: PlayerBinding, window: PlayerWindow, modifier: Modifier = Modifier) {
    val haptic = LocalHapticFeedback.current
    val density = LocalDensity.current
    // The small picture of portrait is too low for a share of its height alone.
    val portrait = LocalConfiguration.current.orientation == Configuration.ORIENTATION_PORTRAIT
    val minimumTravel = if (portrait) with(density) { 120.dp.toPx() } else 0f
    val touches by rememberUpdatedState(
        remember(binding.controller, window, minimumTravel) { Touches(binding, window, haptic, minimumTravel) },
    )
    val direction = LocalLayoutDirection.current
    val system = WindowInsets.systemGestures
    val edgeX = maxOf(system.getLeft(density, direction), system.getRight(density, direction), with(density) { 24.dp.roundToPx() })
    val edgeY = with(density) { 24.dp.toPx() }
    Box(modifier.pointerInput(edgeX, edgeY) { pictureTouches(edgeX.toFloat(), edgeY) { touches } })
    val skip = binding.screen.skip
    LaunchedEffect(skip) {
        if (skip != null) {
            delay(Gestures.SKIP_CHAIN_MS)
            binding.screen.skip = null
        }
    }
}
