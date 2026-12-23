package de.juloc.jularr.phone.player

import de.juloc.jularr.core.api.playback.TvPlaybackV1Client
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.launch
import kotlinx.coroutines.withTimeoutOrNull

/**
 * Sends progress one after another, in a scope that outlives the player: the last save happens while the screen is already
 * gone, and the next session start waits for it, so it continues at the right place.
 */
internal object ProgressSender {
    private const val WAIT_MS = 5_000L
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    private var last: Job? = null

    fun send(
        client: TvPlaybackV1Client,
        sessionId: String,
        place: PlayerPlace,
        ended: Boolean,
        completed: Boolean,
        onSent: () -> Unit = {},
    ) {
        val before = last
        last = scope.launch {
            before?.join()
            try {
                client.update(sessionId, place.positionMs, place.durationMs, ended, completed)
                onSent()
            } catch (cancel: CancellationException) {
                throw cancel
            } catch (_: Exception) {
                // The next save carries the place again; nothing is shown for a missed one.
            }
        }
    }

    suspend fun settle() {
        withTimeoutOrNull(WAIT_MS) { last?.join() }
    }
}
