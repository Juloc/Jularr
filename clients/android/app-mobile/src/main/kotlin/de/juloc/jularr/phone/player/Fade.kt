package de.juloc.jularr.phone.player

import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.tween
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import de.juloc.jularr.phone.ui.PhoneSettings

private const val IN_MS = 90
private const val OUT_MS = 160

/** How far something has faded in. Read [alpha] in a graphics layer, so a frame redraws and composes nothing. */
internal class Fade(visible: Boolean) {
    val alpha = Animatable(if (visible) 1f else 0f)
    /** Still on screen: shown, or on its way out. */
    var present by mutableStateOf(visible)
}

/** A short fade and nothing else; with less motion it is there or not. */
@Composable
internal fun rememberFade(visible: Boolean): Fade {
    val fade = remember { Fade(visible) }
    LaunchedEffect(visible) {
        if (visible) fade.present = true
        val target = if (visible) 1f else 0f
        if (PhoneSettings.lessMotion) fade.alpha.snapTo(target)
        else fade.alpha.animateTo(target, tween(if (visible) IN_MS else OUT_MS))
        fade.present = visible
    }
    return fade
}
