package de.juloc.jularr.phone.player

import de.juloc.jularr.core.app.player.Markers
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch

/** What depends on the running time: the position, saving it, skipping, the skip button and the end card. */
internal class PlayerTicker(private val controller: PlayerController, private val scope: CoroutineScope) {
    private var clock: Job? = null
    private var countdown: Job? = null
    private var creditsWatched: PlayerState? = null

    /** Called on every change of the player; runs the clock while it plays. */
    fun update() {
        val state = controller.state
        derive(state)
        if (state.playing && clock?.isActive != true) {
            clock = scope.launch {
                while (controller.state.playing) {
                    tick(controller.state)
                    delay(TICK_MS)
                }
            }
        }
    }

    fun watchCredits() {
        val state = controller.state
        creditsWatched = state
        derive(state)
        // Over the last frame there are no credits left to watch.
        if (state.ended) controller.finish(completed = true)
    }

    fun stop() {
        clock?.cancel()
        countdown?.cancel()
    }

    private fun tick(state: PlayerState) {
        val player = controller.player.player
        state.positionMs = player.currentPosition.coerceAtLeast(0)
        player.duration.takeIf { it > 0 }?.let { state.durationMs = it }
        controller.tickProgress()
        Markers.automaticSkipTarget(state.positionMs, state.markers, state.preferences)?.let(controller::seekTo)
        derive(state)
    }

    private fun derive(state: PlayerState) {
        val position = state.positionMs
        state.skip = Markers.active(Markers.skipSegments(state.markers, state.preferences), position)
        val credits = Markers.creditsStart(state.markers, state.preferences)
        // Back before the credits, the card may come again.
        if (credits != null && position < credits && creditsWatched === state) creditsWatched = null
        val due = state.phase == PlayerPhase.Running &&
            Markers.endCardDue(state.neighbours.next != null, state.ended, credits, position, creditsWatched === state)
        state.endCard = due
        val counts = due && state.preferences?.autoplayNext == true && (state.playing || state.ended)
        if (!counts) {
            countdown?.cancel()
            countdown = null
            state.countdown = null
        } else if (countdown?.isActive != true) {
            countdown = scope.launch {
                for (second in COUNTDOWN_SECONDS downTo 1) {
                    state.countdown = second
                    delay(1_000)
                }
                if (controller.state === state) controller.next(completed = true)
            }
        }
    }

    private companion object {
        const val TICK_MS = 500L
        const val COUNTDOWN_SECONDS = 8
    }
}
