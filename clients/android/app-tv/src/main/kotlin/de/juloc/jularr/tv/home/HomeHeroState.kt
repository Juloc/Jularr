package de.juloc.jularr.tv.home

import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.LinearEasing
import androidx.compose.animation.core.tween
import androidx.compose.runtime.Stable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.setValue
import de.juloc.jularr.tv.tvMotion
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.launch

/**
 * Which title the hero shows and how it turns to the next one. Animated values are read only in draw and layer blocks, so a
 * turn never recomposes anything but the text that changes at its middle.
 */
@Stable
internal class HomeHeroState {
    /** The title whose text is on screen; it changes in the middle of a turn. */
    var shown by mutableIntStateOf(0)
        private set

    /** The picture under the text, and the one fading in over it. */
    var backdropFrom by mutableIntStateOf(0)
        private set
    var backdropTo by mutableIntStateOf(0)
        private set

    /** Counts the keys pressed, so the pause before the next turn starts anew with each of them. */
    var activity by mutableIntStateOf(0)
        private set

    val mix = Animatable(1f)
    val textAlpha = Animatable(1f)
    val progress = Animatable(0f)

    /** The title that was fully shown last; what a press acts on when no key-down said otherwise. */
    var settled = 0
        private set

    /** The title that was fully shown when a select key went down; used by the click that follows its release. */
    private var pressed: Int? = null
    private val wanted = Channel<Int>(Channel.CONFLATED)

    fun keyPressed() {
        activity++
    }

    fun selectDown() {
        pressed = settled
    }

    /** The index a click acts on, once. */
    fun takePressed(): Int = (pressed ?: settled).also { pressed = null }

    fun turnTo(index: Int) {
        wanted.trySend(index)
    }

    fun reset() {
        shown = 0
        backdropFrom = 0
        backdropTo = 0
        settled = 0
        pressed = null
    }

    /** Runs the turns one after the other; [before] is told the target first, so the remote can move off a button that will go. */
    suspend fun run(before: (Int) -> Unit) {
        for (target in wanted) {
            if (target == settled) continue
            before(target)
            backdropFrom = settled
            backdropTo = target
            mix.snapTo(0f)
            coroutineScope {
                launch { mix.animateTo(1f, tvMotion(tween(FADE_MILLIS))) }
                textAlpha.animateTo(0f, tvMotion(tween(FADE_MILLIS / 2)))
                shown = target
                textAlpha.animateTo(1f, tvMotion(tween(FADE_MILLIS / 2)))
            }
            settled = target
            backdropFrom = target
        }
    }

    /** Fills the current dot over [PAUSE_MILLIS]; then asks for the next title. */
    suspend fun wait(count: Int) {
        progress.snapTo(0f)
        progress.animateTo(1f, tween(PAUSE_MILLIS, easing = LinearEasing))
        turnTo((shown + 1) % count)
    }

    suspend fun stop() = progress.snapTo(0f)

    companion object {
        const val PAUSE_MILLIS = 8_000
        const val FADE_MILLIS = 320
    }
}
