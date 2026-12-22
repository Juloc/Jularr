package de.juloc.jularr.core.app.session

import de.juloc.jularr.core.api.AppApiException
import de.juloc.jularr.core.model.DevicePairingStarted
import de.juloc.jularr.core.model.InstanceCapabilities
import java.io.IOException

/** How often a pairing is claimed, as the pairing contract says. */
const val PAIRING_POLL_MILLIS = 5_000L

/**
 * Waits for a pairing to be confirmed. An expired code is replaced by a new one; a lost connection or a server error is
 * waited out, as the phone may be in the browser meanwhile.
 *
 * [pause] returns after the poll interval, or earlier to claim at once.
 */
class PairingFlow(private val session: DeviceSession, private val pause: suspend () -> Unit) {
    suspend fun run(resume: DevicePairingStarted?, onCode: (DevicePairingStarted) -> Unit): InstanceCapabilities {
        var started = resume ?: session.startPairing()
        onCode(started)
        while (true) {
            pause()
            try {
                // A token claimed before may only be missing its check.
                if (session.hasDeviceToken || session.claimPairing(started.pairingId).isPaired) {
                    return checkNotNull(session.restore()) { "The paired device no longer has a valid session." }
                }
            } catch (failure: AppApiException) {
                when {
                    failure.statusCode == 404 -> {
                        // A replacement pairing invalidates the expired code on the server.
                        started = session.startPairing(started.pairingId)
                        onCode(started)
                    }
                    failure.statusCode < 500 -> throw failure
                }
            } catch (_: IOException) {
                // Ask again after the next pause.
            }
        }
    }
}
