package de.juloc.jularr.phone.connect

import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import de.juloc.jularr.core.api.InstanceAddressClient
import de.juloc.jularr.core.api.TvServerDiscoveryClient
import de.juloc.jularr.core.app.server.PublicAddress
import de.juloc.jularr.core.app.server.ServerOrigin
import de.juloc.jularr.core.model.DevicePairingStarted
import de.juloc.jularr.core.model.DiscoveredJularrServer
import de.juloc.jularr.phone.session.AppSession
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.launch

/** Finds servers and takes an address. [onConnected] gets the pairing that proved the server, if one was needed. */
internal class ConnectModel(
    private val session: AppSession,
    private val scope: CoroutineScope,
    private val onConnected: (DevicePairingStarted?) -> Unit,
) {
    var servers by mutableStateOf<List<DiscoveredJularrServer>>(emptyList())
        private set
    var busy by mutableStateOf(false)
        private set
    var unreachable by mutableStateOf(false)
        private set

    /** Best effort: typing the address always stays possible. */
    suspend fun discover() {
        servers = try {
            TvServerDiscoveryClient().discover()
        } catch (cancel: CancellationException) {
            throw cancel
        } catch (_: Exception) {
            emptyList()
        }
    }

    fun edited() {
        unreachable = false
    }

    fun connect(address: String) {
        if (busy || address.isBlank()) return
        busy = true
        unreachable = false
        scope.launch {
            try {
                val candidates = ServerOrigin.fromInput(address)
                val reached = candidates.firstNotNullOfOrNull { reachBest(it) }
                    ?: error("No Jularr server answers at this address.")
                onConnected(reached.started)
            } catch (cancel: CancellationException) {
                throw cancel
            } catch (_: Exception) {
                // A wrong address, no answer or something that is not Jularr: the same advice helps.
                unreachable = true
            } finally {
                busy = false
            }
        }
    }

    /** A server found at home is used under its public address when it has one, so the app also works away from home. */
    private suspend fun reachBest(origin: String): Reached? =
        PublicAddress.of(origin, InstanceAddressClient()::publicUrl)?.let { reach(it) } ?: reach(origin)

    /** Selects the server when it answers like Jularr; null lets the next address be tried. */
    private suspend fun reach(origin: String): Reached? = try {
        session.device.selectServer(origin)
        val known = session.device.hasDeviceToken || session.accounts().isNotEmpty()
        val started = if (known) null else session.device.startPairing()
        session.settings.origin = origin
        Reached(started)
    } catch (cancel: CancellationException) {
        throw cancel
    } catch (_: Exception) {
        null
    }

    private class Reached(val started: DevicePairingStarted?)
}
