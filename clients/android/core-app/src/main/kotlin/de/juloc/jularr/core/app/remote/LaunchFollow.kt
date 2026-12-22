package de.juloc.jularr.core.app.remote

import de.juloc.jularr.core.api.AppApiException
import de.juloc.jularr.core.api.remote.RemoteLaunchV1
import kotlinx.coroutines.delay
import java.io.IOException

private const val TRIES = 30
private const val PAUSE_MS = 1_000L

/** Waits for the TV to take a launch. False when it expired, is gone or nothing was heard for half a minute. */
suspend fun awaitLaunch(read: suspend () -> RemoteLaunchV1, wait: suspend (Long) -> Unit = { delay(it) }): Boolean {
    repeat(TRIES) {
        val launch = try {
            read()
        } catch (_: AppApiException) {
            return false
        } catch (_: IOException) {
            null
        }
        if (launch?.isDelivered == true) return true
        if (launch?.isExpired == true) return false
        wait(PAUSE_MS)
    }
    return false
}
