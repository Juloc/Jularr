package de.juloc.jularr.phone.player

import android.app.Application
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.lifecycle.AndroidViewModel
import androidx.lifecycle.viewModelScope
import de.juloc.jularr.phone.session.CurrentAccount

/** Why the player's screen has to close. */
internal enum class PlayerEnd { FINISHED, SIGNED_OUT }

/** Keeps the player across rotation; the session is only ended when the screen is left for good. */
internal class PlayerViewModel(application: Application) : AndroidViewModel(application) {
    var controller by mutableStateOf<PlayerController?>(null)
        private set
    var choices: PlayerChoices? = null
        private set
    var ending by mutableStateOf<PlayerEnd?>(null)
        private set
    val screen = PlayerScreenState()

    fun play(account: CurrentAccount, request: PlayRequest) {
        ending = null
        val running = controller?.takeIf { it.account.accountKey == account.accountKey }
        val player = running ?: create(account)
        screen.reset()
        player.play(request.assetId)
    }

    private fun create(account: CurrentAccount): PlayerController {
        controller?.release()
        val created = PlayerController(
            getApplication(), account, viewModelScope,
            onFinished = { ending = PlayerEnd.FINISHED },
            onSignedOut = { ending = PlayerEnd.SIGNED_OUT },
        )
        controller = created
        choices = PlayerChoices(created, viewModelScope)
        return created
    }

    fun release() {
        controller?.release()
        controller = null
        choices = null
    }

    override fun onCleared() = release()
}
