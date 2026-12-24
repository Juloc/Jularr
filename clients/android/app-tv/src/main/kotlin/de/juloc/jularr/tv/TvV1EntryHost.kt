package de.juloc.jularr.tv

import androidx.activity.compose.BackHandler
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Row
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.SideEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.unit.dp
import androidx.tv.material3.Button
import androidx.tv.material3.MaterialTheme
import androidx.tv.material3.Text
import de.juloc.jularr.core.api.AppApiException
import de.juloc.jularr.core.api.InstanceAddressClient
import de.juloc.jularr.core.api.TvServerDiscoveryClient
import de.juloc.jularr.core.app.server.PublicAddress
import de.juloc.jularr.core.model.DevicePairingStarted
import de.juloc.jularr.core.model.DiscoveredJularrServer
import de.juloc.jularr.core.model.InstanceCapabilities
import de.juloc.jularr.tv.account.AccountCodeScreen
import de.juloc.jularr.tv.account.AccountPickerScreen
import de.juloc.jularr.tv.account.pickerAccounts
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import java.util.concurrent.atomic.AtomicBoolean

/**
 * The sign-in gate: server choice, device pairing and the account picker.
 *
 * [onAuthenticated] renders the app once the device is signed in.
 */
@Composable
internal fun TvV1EntryHost(
    settings: TvServerSettings,
    session: TvV1DeviceSession,
    capabilityStore: TvCapabilitiesStore,
    startup: TvStartup,
    firstDraw: TvFirstDraw,
    onAuthenticated: @Composable (
        String, InstanceCapabilities, () -> Unit, () -> Unit, () -> Unit, () -> Unit
    ) -> Unit,
) {
    val storedOrigin = remember { settings.origin }
    var origin by remember { mutableStateOf(storedOrigin) }
    var phase by remember { mutableStateOf(if (storedOrigin == null) TvV1EntryPhase.Setup else TvV1EntryPhase.Restoring) }
    var pairing by remember { mutableStateOf<DevicePairingStarted?>(null) }
    var capabilities by remember { mutableStateOf<InstanceCapabilities?>(null) }
    var error by remember { mutableStateOf<Exception?>(null) }
    var discovered by remember { mutableStateOf<List<DiscoveredJularrServer>>(emptyList()) }
    var discovering by remember { mutableStateOf(false) }
    var discoveryRevision by remember { mutableStateOf(0) }
    val refreshStored = remember { AtomicBoolean(false) }
    val scope = rememberCoroutineScope()
    var connecting by remember { mutableStateOf(false) }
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
                    error = failure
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
                                    val paired = session.restore() ?: throw TvSignInLost()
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
                    error = failure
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
            error = error?.let { tvV1ErrorText(it) },
            busy = connecting,
            discovering = discovering,
            discovered = discovered,
            onDiscoverAgain = { discoveryRevision++ },
            onConnect = { entered ->
                // TvSetupScreen validates the address before it calls this callback.
                connecting = true
                scope.launch {
                    try {
                        val typed = TvServerOrigin.normalize(entered)
                        session.selectServer(typed)
                        val signedIn = session.hasDeviceToken || session.accounts().any { it.hasToken }
                        val chosen = signInOrigin(typed, signedIn, InstanceAddressClient()::publicUrl)
                        capabilityStore.deleteAll()
                        startup.discard()
                        origin = chosen
                        settings.origin = chosen
                        pairing = null
                        capabilities = null
                        error = null
                        phase = TvV1EntryPhase.Restoring
                    } catch (cancel: CancellationException) {
                        throw cancel
                    } catch (failure: Exception) {
                        error = failure
                    } finally {
                        connecting = false
                    }
                }
            },
        )

        TvV1EntryPhase.AccountSelection -> {
            val accounts = remember { pickerAccounts(session.accounts()) }
            fun open(id: String) {
                session.selectAccount(id)
                capabilities = null
                error = null
                phase = TvV1EntryPhase.Restoring
            }
            // BACK returns to the account in use.
            BackHandler(enabled = accounts.any { it.id == session.accountKey }) { phase = TvV1EntryPhase.Restoring }
            AccountPickerScreen(accounts, session.accountKey, onChoose = ::open, onAdd = {
                session.beginNewAccount()
                capabilities = null
                pairing = null
                error = null
                phase = TvV1EntryPhase.Pairing
            })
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
                    description = tvString(R.string.tv_setup_button_connecting),
                ) {
                    Text(origin.orEmpty(), style = MaterialTheme.typography.bodyMedium)
                }
            }
        }

        TvV1EntryPhase.Pairing -> {
            val others = remember { pickerAccounts(session.accounts()).any { it.id != session.accountKey } }
            // Back to the accounts when there is one to go back to, else to the choice of the server.
            fun leave() {
                pairing = null
                error = null
                phase = if (others && session.leavePairing()) TvV1EntryPhase.AccountSelection else TvV1EntryPhase.Setup
            }
            BackHandler(enabled = others, onBack = ::leave)
            AccountCodeScreen(pairing?.code, onBack = ::leave)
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
                // Signing out forgets this account; other accounts on this TV stay.
                capabilityStore.deleteAll()
                capabilities = null
                pairing = null
                session.accountKey?.let(session::removeAccount)
                phase = if (pickerAccounts(session.accounts()).isEmpty()) TvV1EntryPhase.Pairing else TvV1EntryPhase.AccountSelection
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
            title = tvString(R.string.tv_connect_failed),
            description = origin.orEmpty(),
        ) {
            Text(error?.let { tvV1ErrorText(it) }.orEmpty(), color = MaterialTheme.colorScheme.error)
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

/** A server found at home is new to this TV: it is kept under its public address, when it has one, to work away from home too. */
internal suspend fun signInOrigin(typed: String, signedIn: Boolean, publicUrl: suspend (String) -> String?): String =
    if (signedIn) typed else PublicAddress.of(typed, publicUrl) ?: typed

/** A start that has to ask the server shows nothing before this, so a quick answer never flashes a message. */
private const val CHECKING_DELAY_MILLIS = 500L

private enum class TvV1EntryPhase { Setup, Restoring, Pairing, Authenticated, AccountSelection, Failed }

/** The server no longer knows the device it has just paired. */
private class TvSignInLost : Exception()

@Composable
private fun tvV1ErrorText(failure: Exception): String = when (failure) {
    is AppApiException -> tvString(R.string.tv_connect_server_error, failure.statusCode, failure.code)
    is TvSignInLost -> tvString(R.string.tv_connect_signed_out)
    else -> failure.message ?: tvString(R.string.tv_home_error_unreachable)
}
