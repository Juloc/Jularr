package de.juloc.jularr.phone

import android.app.Application
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.lifecycle.AndroidViewModel
import androidx.lifecycle.SavedStateHandle
import androidx.lifecycle.viewModelScope
import de.juloc.jularr.core.app.texts.Texts
import de.juloc.jularr.core.model.DevicePairingStarted
import de.juloc.jularr.core.model.InstanceCapabilities
import de.juloc.jularr.phone.connect.ConnectModel
import de.juloc.jularr.phone.connect.SignInModel
import de.juloc.jularr.phone.session.AppSession
import de.juloc.jularr.phone.session.StartState
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

/** Which part of the app is shown. */
internal sealed interface Stage {
    data object Starting : Stage
    data object Connect : Stage
    data class SignIn(val origin: String) : Stage
    data object Accounts : Stage
    data object Ready : Stage
}

/** Leads from the server to the account: connect, sign in, choose, sign out. */
internal class AppViewModel(application: Application, saved: SavedStateHandle) : AndroidViewModel(application) {
    val session = AppSession(application, viewModelScope)
    val connect = ConnectModel(session, viewModelScope, ::onConnected)
    val signIn = SignInModel(session, saved, viewModelScope, ::onSignedIn)

    var stage by mutableStateOf<Stage>(Stage.Starting)
        private set

    init {
        // The server no longer accepts the account in use: sign in again.
        session.device.onTokenLost = { slot ->
            viewModelScope.launch {
                val lost = session.current
                if (lost?.accountKey == slot) {
                    session.close()
                    session.forgetHome(lost)
                    session.forgetCapabilities()
                    showSignIn(null)
                }
            }
        }
        viewModelScope.launch {
            try {
                // Stored texts, the server and the encrypted accounts are read off the main thread; the splash stays meanwhile.
                val start = withContext(Dispatchers.IO) {
                    Texts.restore(application)
                    session.settings.origin?.let {
                        session.device.selectServer(it)
                        session.readStart()
                    }
                }
                if (start == null) stage = Stage.Connect else route(start)
            } catch (cancel: CancellationException) {
                throw cancel
            } catch (_: Exception) {
                // Stored credentials that cannot be read: connect again rather than overwrite them.
                stage = Stage.Connect
            }
        }
    }

    /** The screen of the selected server's selected account. */
    private fun route(start: StartState? = null) {
        val unfinished = signIn.unfinished()
        when {
            session.device.hasDeviceToken -> openAccount(null, start)
            unfinished != null -> showSignIn(unfinished)
            (start?.accounts ?: session.accounts()).isNotEmpty() -> stage = Stage.Accounts
            else -> showSignIn(null)
        }
    }

    private fun showSignIn(pairing: DevicePairingStarted?) {
        stage = Stage.SignIn(requireNotNull(session.device.origin))
        signIn.start(pairing)
    }

    private fun openAccount(rights: InstanceCapabilities?, start: StartState? = null) {
        val account = session.open(start)
        if (rights != null) account.capabilities = rights
        stage = Stage.Ready
    }

    private fun onConnected(pairing: DevicePairingStarted?) {
        if (pairing != null) showSignIn(pairing) else route()
    }

    private fun onSignedIn(rights: InstanceCapabilities) = openAccount(rights)

    fun retrySignIn() = signIn.start(null)

    /** Back from the pairing: to the other accounts when there are some, else to the choice of the server. */
    fun leaveSignIn() {
        signIn.stop()
        stage = if (session.device.leavePairing()) Stage.Accounts else Stage.Connect
    }

    fun switchAccount() {
        stage = Stage.Accounts
    }

    /** Back from the accounts leads to the one in use, when it still can sign in. */
    fun canLeaveAccounts(): Boolean = session.device.hasDeviceToken

    fun leaveAccounts() = openAccount(session.current?.capabilities)

    fun chooseAccount(id: String) {
        // The list on screen may still name a slot that was since merged into the one in use.
        if (session.accounts().none { it.id == id }) return leaveAccounts()
        session.close()
        session.device.selectAccount(id)
        route()
    }

    fun addAccount() {
        session.close()
        session.device.beginNewAccount()
        showSignIn(null)
    }

    /** Forgets the account on this phone at once, and ends its session on the server as far as that is reachable. */
    fun signOut() {
        val account = session.current ?: return
        session.close()
        session.forgetCapabilities()
        session.forgetHome(account)
        session.device.removeAccount(account.accountKey)
        route()
        viewModelScope.launch {
            try {
                account.profile.signOut()
            } catch (cancel: CancellationException) {
                throw cancel
            } catch (_: Exception) {
                // The token is already forgotten here.
            }
        }
    }

    fun onResume() {
        if (stage is Stage.SignIn) signIn.claimNow()
    }
}
