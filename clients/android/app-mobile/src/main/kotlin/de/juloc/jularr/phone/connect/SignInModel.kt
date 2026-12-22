package de.juloc.jularr.phone.connect

import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.lifecycle.SavedStateHandle
import de.juloc.jularr.core.app.session.PAIRING_POLL_MILLIS
import de.juloc.jularr.core.app.session.PairingFlow
import de.juloc.jularr.core.model.DevicePairingStarted
import de.juloc.jularr.core.model.InstanceCapabilities
import de.juloc.jularr.phone.session.AppSession
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.launch
import kotlinx.coroutines.withTimeoutOrNull

/**
 * The pairing of this phone. The pairing is kept in the saved state: Android may end the app while the person confirms the
 * code in the browser.
 */
internal class SignInModel(
    private val session: AppSession,
    private val saved: SavedStateHandle,
    private val scope: CoroutineScope,
    private val onSignedIn: (InstanceCapabilities) -> Unit,
) {
    var code by mutableStateOf<String?>(null)
        private set
    var failed by mutableStateOf(false)
        private set

    private val now = Channel<Unit>(Channel.CONFLATED)
    private var job: Job? = null

    /** The pairing begun before the app was ended, when it belongs to the selected account. */
    fun unfinished(): DevicePairingStarted? {
        if (saved.get<String>(KEY_SLOT) != session.device.accountKey) return null
        return DevicePairingStarted(
            saved.get<String>(KEY_ID) ?: return null,
            saved.get<String>(KEY_CODE) ?: return null,
            saved.get<String>(KEY_EXPIRES) ?: return null,
        )
    }

    fun start(started: DevicePairingStarted?) {
        job?.cancel()
        failed = false
        code = started?.code
        job = scope.launch {
            try {
                val flow = PairingFlow(session.device) { withTimeoutOrNull(PAIRING_POLL_MILLIS) { now.receive() } }
                val rights = flow.run(started) {
                    code = it.code
                    keep(it)
                }
                keep(null)
                onSignedIn(rights)
            } catch (cancel: CancellationException) {
                throw cancel
            } catch (_: Exception) {
                keep(null)
                failed = true
            }
        }
    }

    /** The person may just have come back from the browser: claim without waiting. */
    fun claimNow() {
        now.trySend(Unit)
    }

    fun stop() {
        job?.cancel()
        keep(null)
    }

    private fun keep(started: DevicePairingStarted?) {
        saved[KEY_SLOT] = started?.let { session.device.accountKey }
        saved[KEY_ID] = started?.pairingId
        saved[KEY_CODE] = started?.code
        saved[KEY_EXPIRES] = started?.expiresAt
    }

    private companion object {
        const val KEY_SLOT = "pairing_slot"
        const val KEY_ID = "pairing_id"
        const val KEY_CODE = "pairing_code"
        const val KEY_EXPIRES = "pairing_expires"
    }
}
