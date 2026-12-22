package de.juloc.jularr.core.app.player

import de.juloc.jularr.core.api.AppApiException
import kotlinx.coroutines.delay

/**
 * Only the explicit `storage_waking` answer is asked again; a missing or offline storage is returned unchanged. Cancelling
 * stops the loop.
 */
suspend fun <T> retryWhileStorageWaking(
    start: suspend () -> T,
    onWaiting: (attempt: Int, maximum: Int) -> Unit = { _, _ -> },
    maxAttempts: Int = 9,
    retryDelayMs: Long = 8_000L,
    wait: suspend (Long) -> Unit = { delay(it) },
): T {
    require(maxAttempts in 1..20)
    for (attempt in 1..maxAttempts) {
        try {
            return start()
        } catch (failure: AppApiException) {
            if (failure.code != "storage_waking" || attempt == maxAttempts) throw failure
            onWaiting(attempt, maxAttempts)
            wait(retryDelayMs)
        }
    }
    error("Unreachable playback retry state")
}
