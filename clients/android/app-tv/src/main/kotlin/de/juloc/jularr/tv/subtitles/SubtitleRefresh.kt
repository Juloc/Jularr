package de.juloc.jularr.tv.subtitles

import de.juloc.jularr.core.api.AppApiException
import de.juloc.jularr.core.api.playbackextras.TvV1SubtitlePart
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.delay
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import java.io.IOException

private const val LOOK_MS = 1_000L
/** A part starts this far before the position it was asked for. */
private const val BEFORE_MS = 30_000L
private const val NEAR_END_MS = 60_000L
private const val AGAIN_MS = 60_000L
private const val SOONEST_MS = 15_000L
private const val FAILED_PAUSE_MS = 15_000L
/** A position this far from the last asked one was sought, not played. */
private const val SOUGHT_MS = 10_000L
private val FIRST_PAUSES_MS = longArrayOf(5_000, 10_000, 20_000, 30_000)

/** A failure that may be gone on the next try: no answer in time, no connection, or the server's own trouble. */
internal fun isPassing(failure: Throwable): Boolean = when (failure) {
    is AppApiException -> failure.statusCode >= 500 || failure.statusCode == 408 || failure.statusCode == 429
    is IOException -> true
    else -> false
}

/** Whether to ask again for a track of which only the part up to [untilMs] is here, [sinceMs] after asking at [askedMs]. */
internal fun isPartDue(positionMs: Long, askedMs: Long, untilMs: Long, sinceMs: Long): Boolean {
    val isOutside = positionMs < askedMs - BEFORE_MS || positionMs > untilMs
    if (isOutside && kotlin.math.abs(positionMs - askedMs) > SOUGHT_MS) return true
    if ((isOutside || positionMs >= untilMs - NEAR_END_MS) && sinceMs >= SOONEST_MS) return true
    return sinceMs >= AGAIN_MS
}

/**
 * One chosen track: loads it, and while the server only has a part of it keeps asking until the whole track is there.
 * One call at a time. Positions are in the track's own time.
 */
internal class SubtitleRefresh<T>(
    private val load: suspend (positionMs: Long) -> TvV1SubtitlePart<T>,
    private val position: () -> Long,
    private val now: () -> Long,
    /** Takes a part that arrived after the track was no longer wanted. */
    private val discard: (T) -> Unit = {},
    private val pause: suspend (Long) -> Unit = { delay(it) },
    private val slowAfterMs: Long = 1_500,
) {
    /**
     * Hands every loaded part to [onPart] until the whole track is shown. [onSlow] tells that the first one takes long.
     * Throws when the first load fails for good, and on a refused device at any time.
     */
    suspend fun run(onSlow: (Boolean) -> Unit, onPart: (T) -> Unit) {
        var asked = 0L
        var part = coroutineScope {
            val slow = launch {
                delay(slowAfterMs)
                onSlow(true)
            }
            try {
                first { asked = it }
            } finally {
                slow.cancel()
                onSlow(false)
            }
        }
        while (true) {
            if (!currentCoroutineContext().isActive) discard(part.value)
            currentCoroutineContext().ensureActive()
            onPart(part.value)
            val until = part.untilMs ?: return
            val since = now()
            while (!isPartDue(position(), asked, until, now() - since)) pause(LOOK_MS)
            part = again { asked = it }
        }
    }

    private suspend fun first(onAsk: (Long) -> Unit): TvV1SubtitlePart<T> {
        var failures = 0
        while (true) {
            try {
                return ask(onAsk)
            } catch (cancel: CancellationException) {
                throw cancel
            } catch (failure: Exception) {
                currentCoroutineContext().ensureActive()
                if (!isPassing(failure)) throw failure
                pause(FIRST_PAUSES_MS[failures.coerceAtMost(FIRST_PAUSES_MS.lastIndex)])
                failures++
            }
        }
    }

    /** The part on screen stays until a newer one is there, whatever goes wrong meanwhile. */
    private suspend fun again(onAsk: (Long) -> Unit): TvV1SubtitlePart<T> {
        while (true) {
            try {
                return ask(onAsk)
            } catch (cancel: CancellationException) {
                throw cancel
            } catch (failure: Exception) {
                currentCoroutineContext().ensureActive()
                if ((failure as? AppApiException)?.statusCode == 401) throw failure
                pause(FAILED_PAUSE_MS)
            }
        }
    }

    private suspend fun ask(onAsk: (Long) -> Unit): TvV1SubtitlePart<T> {
        val at = position().coerceAtLeast(0)
        onAsk(at)
        return load(at)
    }
}
