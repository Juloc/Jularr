package de.juloc.jularr.phone.session

import android.content.Context
import android.os.Build
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import de.juloc.jularr.core.app.server.ServerSettings
import de.juloc.jularr.core.app.session.AccountSlots
import de.juloc.jularr.core.app.session.DeviceSession
import de.juloc.jularr.core.app.session.SavedAccount
import de.juloc.jularr.core.app.session.SessionStore
import de.juloc.jularr.core.app.session.accountName
import de.juloc.jularr.core.app.session.pickerAccounts
import de.juloc.jularr.core.app.storage.CapabilitiesStore
import de.juloc.jularr.core.app.storage.JsonFiles
import de.juloc.jularr.core.app.storage.accountFileKey
import de.juloc.jularr.core.app.texts.Texts
import de.juloc.jularr.core.model.DevicePlatform
import de.juloc.jularr.phone.player.PlayerAccount
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import java.io.File

/** The one holder of the server, the accounts and the clients of the current account. */
internal class AppSession(private val context: Context, private val scope: CoroutineScope) {
    val settings = ServerSettings(context)
    val device = DeviceSession(AccountSlots(SessionStore(context)), Build.MODEL, DevicePlatform.Android)
    private val capabilityStore = CapabilitiesStore(JsonFiles(File(context.filesDir, "mobile-capabilities")))
    private var refresh: Job? = null

    var current by mutableStateOf<CurrentAccount?>(null)
        private set

    /** The accounts that can still sign in. */
    fun accounts(): List<SavedAccount> = pickerAccounts(device.accounts())

    /** Builds the clients of the selected account; the server is asked in the background. */
    fun open(): CurrentAccount {
        refresh?.cancel()
        val origin = requireNotNull(device.origin)
        val slot = requireNotNull(device.accountKey)
        val account = CurrentAccount(origin, slot, device.authenticatedTokenStore())
        val saved = accounts()
        account.name = saved.firstOrNull { it.id == slot }?.let(::accountName).orEmpty()
        account.colorIndex = saved.indexOfFirst { it.id == slot }.coerceAtLeast(0)
        current = account
        PlayerAccount.current.value = account
        refresh = scope.launch { load(account) }
        return account
    }

    fun close() {
        refresh?.cancel()
        current = null
        PlayerAccount.current.value = null
    }

    fun forgetCapabilities() = capabilityStore.deleteAll()

    private suspend fun load(account: CurrentAccount) {
        val key = accountFileKey(account.origin, account.accountKey)
        account.capabilities = account.capabilities ?: withContext(Dispatchers.IO) { capabilityStore.read(key) }
        // A revoked token is reported by the token store; an unreachable server leaves what is known.
        quietly {
            device.restore()?.let {
                account.capabilities = it
                withContext(Dispatchers.IO) { capabilityStore.write(key, it) }
            }
        }
        quietly {
            account.profile.profiles().firstOrNull()?.displayName?.let {
                account.name = it
                device.nameAccount(account.accountKey, it)
            }
        }
        quietly {
            val texts = account.profile.texts(Texts.PREFIX)
            if (texts.texts.isNotEmpty()) Texts.replace(context, texts.locale, texts.texts)
        }
    }

    private suspend fun quietly(ask: suspend () -> Unit) {
        try {
            ask()
        } catch (cancel: CancellationException) {
            throw cancel
        } catch (_: Exception) {
            // The next start asks again.
        }
    }
}
