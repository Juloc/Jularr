package de.juloc.jularr.tv

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Row
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.SideEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.unit.dp
import androidx.tv.material3.Button
import androidx.tv.material3.MaterialTheme
import androidx.tv.material3.Text
import de.juloc.jularr.core.api.AppApiException
import de.juloc.jularr.core.api.TvServerDiscoveryClient
import de.juloc.jularr.core.model.DevicePairingStarted
import de.juloc.jularr.core.model.DiscoveredJularrServer
import de.juloc.jularr.core.model.InstanceCapabilities
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.isActive
import kotlinx.coroutines.withContext
import java.util.concurrent.atomic.AtomicBoolean

/**
 * Clean-start authentication gate for the original TV app. Reuses the original setup and
 * centered-panel components. It does not enter the legacy controller after pairing: that
 * controller still requests /api/client/v1 and must only be reconnected with the v1 catalog.
 *
 * [onAuthenticated] renders the live V1 catalog after device authentication.
 */
@Composable
internal fun TvV1EntryHost(
    settings: TvServerSettings,
    session: TvV1DeviceSession,
    capabilityStore: TvCapabilitiesStore,
    startup: TvStartup,
    firstDraw: TvFirstDraw,
    onAuthenticated: @Composable (
        String, InstanceCapabilities, () -> Unit, () -> Unit, () -> Unit, () -> Unit, () -> Unit
    ) -> Unit,
) {
    val storedOrigin = remember { settings.origin }
    var origin by remember { mutableStateOf(storedOrigin) }
    var phase by remember { mutableStateOf(if (storedOrigin == null) TvV1EntryPhase.Setup else TvV1EntryPhase.Restoring) }
    var pairing by remember { mutableStateOf<DevicePairingStarted?>(null) }
    var capabilities by remember { mutableStateOf<InstanceCapabilities?>(null) }
    var error by remember { mutableStateOf<String?>(null) }
    var discovered by remember { mutableStateOf<List<DiscoveredJularrServer>>(emptyList()) }
    var discovering by remember { mutableStateOf(false) }
    var discoveryRevision by remember { mutableStateOf(0) }
    val refreshStored = remember { AtomicBoolean(false) }
    suspend fun storeCapabilities(restored: InstanceCapabilities) {
        val key = tvAccountKey(requireNotNull(origin), session.accountKey)
        withContext(Dispatchers.IO) { capabilityStore.write(key, restored) }
    }

    // LAN discovery is best-effort: manual URL setup stays available throughout.
    LaunchedEffect(phase, discoveryRevision) {
        if (phase != TvV1EntryPhase.Setup) return@LaunchedEffect
        discovering = true
        try {
            discovered = TvServerDiscoveryClient().discover()
        } catch (cancel: CancellationException) {
            throw cancel
        } catch (_: Exception) {
            discovered = emptyList()
        } finally {
            discovering = false
        }
    }

    LaunchedEffect(origin, phase) {
        if (origin == null) return@LaunchedEffect

        when (phase) {
            TvV1EntryPhase.Restoring -> {
                try {
                    val start = startup.first()?.takeIf { it.origin == origin }
                    val stored = if (start != null) start.capabilities else {
                        session.selectServer(requireNotNull(origin))
                        val key = tvAccountKey(requireNotNull(origin), session.accountKey)
                        if (session.hasDeviceToken) withContext(Dispatchers.IO) { capabilityStore.read(key) } else null
                    }
                    if (stored != null) {
                        capabilities = stored
                        refreshStored.set(true)
                        phase = TvV1EntryPhase.Authenticated
                        return@LaunchedEffect
                    }
                    val restored = session.restore()
                    if (restored == null) {
                        phase = TvV1EntryPhase.Pairing
                    } else {
                        storeCapabilities(restored)
                        capabilities = restored
                        phase = TvV1EntryPhase.Authenticated
                    }
                } catch (cancel: CancellationException) {
                    throw cancel
                } catch (failure: Exception) {
                    error = failure.tvV1FriendlyError()
                    phase = TvV1EntryPhase.Failed
                }
            }

            TvV1EntryPhase.Pairing -> {
                var replacingId: String? = null
                try {
                    while (isActive) {
                        pairing = null
                        val started = session.startPairing(replacingId)
                        pairing = started
                        replacingId = started.pairingId
                        try {
                            while (isActive) {
                                // The v1 pairing contract specifies five-second polling.
                                delay(5_000L)
                                val claimed = session.claimPairing(started.pairingId)
                                if (claimed.isPaired) {
                                    val paired = requireNotNull(session.restore()) {
                                        "The paired device no longer has a valid session."
                                    }
                                    storeCapabilities(paired)
                                    capabilities = paired
                                    phase = TvV1EntryPhase.Authenticated
                                    return@LaunchedEffect
                                }
                            }
                        } catch (cancel: CancellationException) {
                            throw cancel
                        } catch (expired: AppApiException) {
                            if (expired.statusCode != 404) throw expired
                            // A replacement pairing invalidates the expired code server-side.
                        }
                    }
                } catch (cancel: CancellationException) {
                    throw cancel
                } catch (failure: Exception) {
                    error = failure.tvV1FriendlyError()
                    phase = TvV1EntryPhase.Failed
                }
            }

            else -> Unit
        }
    }

    // A start from stored capabilities opens at once; the server is asked in the background afterwards.
    LaunchedEffect(phase) {
        if (phase != TvV1EntryPhase.Authenticated || !refreshStored.getAndSet(false)) return@LaunchedEffect
        val current = capabilities ?: return@LaunchedEffect
        when (val result = refreshCapabilities(current) { session.restore() }) {
            TvCapabilitiesRefresh.Unchanged, TvCapabilitiesRefresh.Unreachable -> Unit
            is TvCapabilitiesRefresh.Changed -> {
                storeCapabilities(result.capabilities)
                capabilities = result.capabilities
            }
            TvCapabilitiesRefresh.Expired -> {
                capabilityStore.deleteAll()
                pairing = null
                capabilities = null
                phase = TvV1EntryPhase.Pairing
            }
        }
    }

    // The start window stays until the first state is known: a real screen, or the home snapshot being drawn.
    SideEffect { if (phase != TvV1EntryPhase.Restoring) firstDraw.release() }

    when (phase) {
        TvV1EntryPhase.Setup -> TvSetupScreen(
            initialOrigin = origin.orEmpty(),
            error = error,
            busy = false,
            discovering = discovering,
            discovered = discovered,
            onDiscoverAgain = { discoveryRevision++ },
            onConnect = { entered ->
                // TvSetupScreen validates the address before it calls this callback.
                capabilityStore.deleteAll()
                startup.discard()
                origin = TvServerOrigin.normalize(entered)
                settings.origin = origin
                pairing = null
                capabilities = null
                error = null
                phase = TvV1EntryPhase.Restoring
            },
        )

        TvV1EntryPhase.AccountSelection -> TvCenteredPanel(
            title = "Account auswählen",
            description = "Jede Anmeldung besitzt einen eigenen verschlüsselten Geräte-Token.",
        ) {
            session.accounts().forEach { account ->
                Button(onClick = {
                    session.selectAccount(account.id)
                    capabilities = null
                    error = null
                    phase = TvV1EntryPhase.Restoring
                }) {
                    Text(account.label + if (account.hasToken) "" else " · Kopplung erforderlich")
                }
            }
            Button(onClick = {
                session.beginNewAccount()
                capabilities = null
                pairing = null
                error = null
                phase = TvV1EntryPhase.Pairing
            }) { Text(tvString(R.string.tv_account_pair_another)) }
            Button(onClick = {
                phase = TvV1EntryPhase.Restoring
            }) { Text(tvString(R.string.tv_action_cancel)) }
        }

        TvV1EntryPhase.Restoring -> {
            var checking by remember { mutableStateOf(false) }
            LaunchedEffect(Unit) {
                delay(CHECKING_DELAY_MILLIS)
                checking = true
            }
            if (checking) {
                TvCenteredPanel(
                    title = "Jularr TV",
                    description = "Verbindung zur Jularr-Instanz wird geprüft.",
                ) {
                    Text(origin.orEmpty(), style = MaterialTheme.typography.bodyMedium)
                }
            }
        }

        TvV1EntryPhase.Pairing -> TvCenteredPanel(
            title = "Gerät verbinden",
            description = origin.orEmpty(),
        ) {
            Text(
                text = pairing?.code ?: "Pairing-Code wird angefordert …",
                style = MaterialTheme.typography.displayMedium,
            )
            Text(
                text = "Öffne Jularr auf deinem Smartphone oder Computer, gib den Code " +
                    "unter Geräte koppeln ein und bestätige das Gerät.",
                style = MaterialTheme.typography.bodyLarge,
            )
            Text(
                text = "Die Verbindung wird alle fünf Sekunden geprüft. " +
                    "Ein abgelaufener Code wird automatisch erneuert.",
                style = MaterialTheme.typography.bodyMedium,
            )
            Button(onClick = {
                pairing = null
                error = null
                phase = TvV1EntryPhase.Setup
            }) {
                Text(tvString(R.string.tv_login_button_change_server))
            }
        }

        TvV1EntryPhase.Authenticated -> onAuthenticated(
            requireNotNull(origin),
            requireNotNull(capabilities),
            {
                // A revoked bearer cannot reuse an authenticated catalog screen.
                capabilityStore.deleteAll()
                pairing = null
                capabilities = null
                phase = TvV1EntryPhase.Pairing
            },
            {
                // Changing profiles rotates the device bearer; reload permissions and
                // discard the previous profile's cached library/continue data.
                capabilityStore.deleteAll()
                capabilities = null
                phase = TvV1EntryPhase.Restoring
            },
            {
                capabilityStore.deleteAll()
                capabilities = null
                pairing = null
                phase = TvV1EntryPhase.Pairing
            },
            {
                capabilityStore.deleteAll()
                capabilities = null
                pairing = null
                phase = TvV1EntryPhase.Setup
            },
            {
                // The current viewer's catalog is disposed while choosing another
                // device bearer. Do not touch other saved slots.
                capabilities = null
                phase = TvV1EntryPhase.AccountSelection
            },
        )

        TvV1EntryPhase.Failed -> TvCenteredPanel(
            title = "Verbindung fehlgeschlagen",
            description = origin.orEmpty(),
        ) {
            Text(error ?: "Unbekannter Verbindungsfehler", color = MaterialTheme.colorScheme.error)
            Row(horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                Button(onClick = {
                    error = null
                    phase = TvV1EntryPhase.Restoring
                }) {
                    Text(tvString(R.string.tv_action_retry))
                }
                Button(onClick = {
                    error = null
                    pairing = null
                    phase = TvV1EntryPhase.Setup
                }) {
                    Text(tvString(R.string.tv_login_button_change_server))
                }
            }
        }
    }
}

/** A start that has to ask the server shows nothing before this, so a quick answer never flashes a message. */
private const val CHECKING_DELAY_MILLIS = 500L

private enum class TvV1EntryPhase { Setup, Restoring, Pairing, Authenticated, AccountSelection, Failed }

private fun Exception.tvV1FriendlyError(): String =
    when (this) {
        is AppApiException -> "Serverfehler $statusCode ($code)"
        else -> message ?: "Verbindung zur Jularr-Instanz fehlgeschlagen."
    }
