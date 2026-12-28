package de.juloc.jularr.tv.remote

import de.juloc.jularr.core.api.AppApiException
import de.juloc.jularr.core.api.playback.TvRemoteStateV1
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.delay
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.withTimeoutOrNull
import kotlin.math.abs

/** A position further than this from where playing would have brought it is a seek. */
private const val SEEK_MS = 2_500L

/**
 * Sends what the TV shows: a change at once, at most one every [gapMs], and while a film runs every [beatMs], so that a
 * phone can count in between. A change that falls into the gap is sent after it.
 */
internal class RemoteReporter(
    private val send: suspend (TvRemoteStateV1) -> Unit,
    private val onUnauthorized: () -> Unit,
    private val now: () -> Long,
    private val gapMs: Long = 250,
    private val beatMs: Long = 10_000,
) {
    /** Runs until cancelled, the server no longer knows this device, or it has no phone remote. */
    suspend fun run(states: StateFlow<TvRemoteStateV1>) {
        val backoff = RemoteBackoff()
        var sent: TvRemoteStateV1? = null
        var sentAt = 0L
        while (true) {
            val current = states.value
            val last = sent
            if (last == null || isChange(last, current, now() - sentAt) || current.isPlaying && now() - sentAt >= beatMs) {
                try {
                    send(current)
                    backoff.reset()
                    sent = current
                    sentAt = now()
                    delay(gapMs)
                } catch (cancel: CancellationException) {
                    throw cancel
                } catch (failure: Exception) {
                    currentCoroutineContext().ensureActive()
                    val status = (failure as? AppApiException)?.statusCode
                    if (status == 401) onUnauthorized()
                    if (status == 401 || status == 404) return
                    sent = null
                    delay(backoff.next())
                }
            } else if (current.isPlaying) {
                withTimeoutOrNull(sentAt + beatMs - now()) { states.first { it != current } }
            } else {
                states.first { it != current }
            }
        }
    }

    /** The position moving on while playing is no change; a jump of it is. */
    private fun isChange(last: TvRemoteStateV1, current: TvRemoteStateV1, elapsedMs: Long): Boolean {
        if (last.copy(positionMs = null) != current.copy(positionMs = null)) return true
        val from = last.positionMs
        val to = current.positionMs
        if (from == null || to == null) return from != to
        val expected = from + if (last.isPlaying) (elapsedMs * last.speed).toLong() else 0L
        return abs(to - expected) > SEEK_MS
    }
}
