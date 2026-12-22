package de.juloc.jularr.phone.session

import android.content.Context
import android.os.Build
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import de.juloc.jularr.core.app.home.HomeData
import de.juloc.jularr.core.app.home.HomeSnapshotStore
import de.juloc.jularr.core.app.search.RecentSearches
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
import de.juloc.jularr.core.model.InstanceCapabilities
import de.juloc.jularr.phone.player.PlayerAccount
import java.io.File
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

/** What a start reads from the phone before the first page is chosen, so none of it runs on the main thread. */
internal class StartState(val accounts: List<SavedAccount>, val capabilities: InstanceCapabilities?, val home: HomeData?)

/** The one holder of the server, the accounts and the clients of the current account. */
internal class AppSession(private val context: Context, private val scope: CoroutineScope) {
    val settings = ServerSettings(context)
    val device = DeviceSession(AccountSlots(SessionStore(context)), Build.MODEL, DevicePlatform.Android)
    private val capabilityStore = CapabilitiesStore(JsonFiles(File(context.filesDir, "mobile-capabilities")))
    private val homeSnapshots = HomeSnapshotStore(JsonFiles(File(context.cacheDir, "mobile-home")))
    private val recentSearches = RecentSearches(JsonFiles(File(context.filesDir, "mobile-searches")))
    private var refresh: Job? = null

    var current by mutableStateOf<CurrentAccount?>(null)
        private set

    /** The accounts that can still sign in. */
    fun accounts(): List<SavedAccount> = pickerAccounts(device.accounts())

    /**
     * The accounts (decrypted with the Keystore), and what the selected one knew last: its rights and its Home. Reads files;
     * call it off the main thread.
     */
    fun readStart(): StartState {
        val accounts = accounts()
        val origin = device.origin
        val slot = device.accountKey
        if (origin == null || slot == null || !device.hasDeviceToken) return StartState(accounts, null, null)
        val key = accountFileKey(origin, slot)
        return StartState(accounts, capabilityStore.read(key), homeSnapshots.read(key))
    }

    /** Builds the clients of the selected account; the server is asked in the background. */
    fun open(start: StartState? = null): CurrentAccount {
        refresh?.cancel()
        val origin = requireNotNull(device.origin)
        val slot = requireNotNull(device.accountKey)
        current?.close()
        val account = CurrentAccount(
            origin, slot, device.authenticatedTokenStore(), homeSnapshots, accountFileKey(origin, slot), recentSearches,
            start?.home,
        )
        account.capabilities = start?.capabilities
        val saved = start?.accounts ?: accounts()
        account.name = saved.firstOrNull { it.id == slot }?.let(::accountName).orEmpty()
        account.colorIndex = saved.indexOfFirst { it.id == slot }.coerceAtLeast(0)
        current = account
        PlayerAccount.current.value = account
        refresh = scope.launch { load(account) }
        return account
    }

    fun close() {
        refresh?.cancel()
        current?.close()
        current = null
        PlayerAccount.current.value = null
    }

    fun forgetCapabilities() = capabilityStore.deleteAll()

    /** Nothing of Home and no search stays on the phone for an account that leaves it. */
    fun forgetHome(account: CurrentAccount) {
        val key = accountFileKey(account.origin, account.accountKey)
        homeSnapshots.delete(key)
        recentSearches.forget(key)
    }

    /** Asks the server again after it did not answer. */
    fun reload() {
        val account = current ?: return
        refresh?.cancel()
        account.unreachable = false
        refresh = scope.launch { load(account) }
    }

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
        account.unreachable = account.capabilities == null
        quietly {
            val profile = account.profile.profiles().firstOrNull() ?: return@quietly
            account.name = profile.displayName
            val saved = withContext(Dispatchers.IO) {
                device.nameAccount(account.accountKey, profile.displayName)
                // The account's own profile says who it is: pairing the same person again leaves one entry.
                if (profile.isOwned) keepOneSlot(account, profile.id)
                accounts()
            }
            account.colorIndex = saved.indexOfFirst { it.id == account.accountKey }.coerceAtLeast(0)
        }
        quietly {
            val texts = account.profile.texts(Texts.PREFIX)
            if (texts.texts.isNotEmpty()) Texts.replace(context, texts.locale, texts.texts)
        }
    }

    /** Drops other slots of the same user, with what was kept on the phone for them. */
    private fun keepOneSlot(account: CurrentAccount, userId: Long) {
        device.identifyAccount(account.accountKey, userId).forEach {
            val key = accountFileKey(account.origin, it)
            homeSnapshots.delete(key)
            recentSearches.forget(key)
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
