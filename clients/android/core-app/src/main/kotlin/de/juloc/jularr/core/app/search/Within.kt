package de.juloc.jularr.core.app.search

import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.async
import kotlinx.coroutines.cancel
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.withTimeoutOrNull
import java.io.IOException

/**
 * [block]'s answer within [timeoutMs], else a failure. A blocking read cannot be cut off, so [block] runs on its own and a
 * late one is left to end without being waited for.
 */
internal suspend fun <T> within(timeoutMs: Long, block: suspend () -> T): Result<T> {
    val alone = CoroutineScope(currentCoroutineContext().minusKey(Job) + SupervisorJob())
    try {
        val answer = alone.async { runCatching { block() } }
        return withTimeoutOrNull(timeoutMs) { answer.await() } ?: Result.failure(IOException("No answer in time."))
    } finally {
        alone.cancel()
    }
}
