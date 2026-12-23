package de.juloc.jularr.tv.remote

import de.juloc.jularr.core.api.AppApiException
import de.juloc.jularr.core.api.playback.TvLaunchV1
import de.juloc.jularr.core.api.playback.TvRemoteCommandV1
import de.juloc.jularr.core.api.playback.TvRemoteV1Client
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.delay
import kotlinx.coroutines.ensureActive

private const val WAIT_SECONDS = 25
private const val OLD_ASK_MS = 4_000L

/** An empty answer that comes at once would turn the waiting call into a busy loop. */
private const val SHORT_ANSWER_MS = 1_000L

/** Time for a page to react to one command before the next of the same answer. */
private const val BETWEEN_COMMANDS_MS = 30L

/**
 * The TV's one waiting call: it hands over what phones pressed and "Play on TV". A server without the phone remote
 * answers 404 and is asked for launches only, as before.
 */
internal class RemoteLink(
    private val remote: TvRemoteV1Client,
    private val oldLaunch: suspend () -> TvLaunchV1?,
    private val onCommand: (TvRemoteCommandV1) -> Unit,
    private val onLaunch: (TvLaunchV1) -> Unit,
    private val onUnauthorized: () -> Unit,
    private val now: () -> Long,
    private val pause: suspend (Long) -> Unit = { delay(it) },
) {
    /** Runs until cancelled or the server no longer knows this device. Commands are dropped while [isAllowed] is off. */
    suspend fun run(isAllowed: Boolean) {
        val backoff = RemoteBackoff()
        var isOld = false
        while (true) {
            try {
                if (isOld) {
                    oldLaunch()?.let(onLaunch)
                    backoff.reset()
                    pause(OLD_ASK_MS)
                } else {
                    val asked = now()
                    val next = remote.next(isAllowed, WAIT_SECONDS)
                    backoff.reset()
                    next.launch?.let(onLaunch)
                    if (isAllowed) next.commands.forEachIndexed { index, command ->
                        if (index > 0) pause(BETWEEN_COMMANDS_MS)
                        onCommand(command)
                    }
                    if (next.launch == null && next.commands.isEmpty() && now() - asked < SHORT_ANSWER_MS) pause(SHORT_ANSWER_MS)
                }
            } catch (cancel: CancellationException) {
                throw cancel
            } catch (failure: Exception) {
                // A call closed because the app stopped fails with an I/O error.
                currentCoroutineContext().ensureActive()
                val status = (failure as? AppApiException)?.statusCode
                if (status == 401) {
                    onUnauthorized()
                    return
                }
                if (status == 404 && !isOld) isOld = true else pause(backoff.next())
            }
        }
    }
}
