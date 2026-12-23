package de.juloc.jularr.core.app.remote

import de.juloc.jularr.core.api.AppApiException
import de.juloc.jularr.core.api.remote.RemoteCommandV1
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import java.io.IOException

/** A press older than this is not sent any more: it would surprise. */
const val COMMAND_MAX_AGE_MS = 3_000L
private const val RETRY_MS = 250L

/**
 * Sends the commands one after another, in the order pressed. A lost connection is tried again with the same command and so
 * the same id. Use it from one thread.
 */
class CommandQueue(
    private val scope: CoroutineScope,
    private val now: () -> Long,
    private val send: suspend (tvId: String, command: RemoteCommandV1) -> Unit,
    private val failed: (tvId: String, code: String?) -> Unit,
) {
    private class Waiting(val tvId: String, val command: RemoteCommandV1, val at: Long)

    private val waiting = ArrayDeque<Waiting>()
    private var worker: Job? = null

    fun offer(tvId: String, command: RemoteCommandV1) {
        // Only the newest text counts: it replaces one that still waits right before it.
        val last = waiting.lastOrNull()
        if (command.type == "text" && last?.command?.type == "text" && last.tvId == tvId) waiting.removeLast()
        waiting.addLast(Waiting(tvId, command, now()))
        if (worker?.isActive == true) return
        worker = scope.launch {
            while (true) deliver(waiting.removeFirstOrNull() ?: break)
        }
    }

    private suspend fun deliver(next: Waiting) {
        while (now() - next.at <= COMMAND_MAX_AGE_MS) {
            try {
                return send(next.tvId, next.command)
            } catch (cancel: CancellationException) {
                throw cancel
            } catch (refused: AppApiException) {
                return failed(next.tvId, refused.code)
            } catch (_: IOException) {
                delay(RETRY_MS)
            } catch (_: Exception) {
                break
            }
        }
        failed(next.tvId, null)
    }
}
