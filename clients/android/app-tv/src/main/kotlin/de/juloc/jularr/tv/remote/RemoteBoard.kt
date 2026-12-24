package de.juloc.jularr.tv.remote

import de.juloc.jularr.core.api.playback.TvRemoteStateV1
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow

/** The running player, as a phone reaches it. */
internal interface RemotePlayerPort {
    fun run(action: RemoteAction.Player)

    /** Ends the playback as BACK does, so the position is kept. */
    fun leave()
}

/** A focused text field that a phone may type into; never a server address, a sign-in or a password. */
internal interface RemoteTextPort {
    /** Replaces the whole text, as typing does. */
    fun type(text: String)

    /** As the keyboard's own search key. */
    fun submit()
}

/** Where the pages say what they show and what a phone can reach on them. Main thread only. */
internal class RemoteBoard {
    var player: RemotePlayerPort? = null
        private set
    var textField: RemoteTextPort? = null
        private set
    private var playing: TvRemoteStateV1? = null
    private var typed: String? = null

    private val mutableState = MutableStateFlow(TvRemoteStateV1())

    /** What the TV shows right now. */
    val state: StateFlow<TvRemoteStateV1> = mutableState.asStateFlow()

    fun showPlayer(port: RemotePlayerPort, shown: TvRemoteStateV1) {
        player = port
        playing = shown
        publish()
    }

    fun leavePlayer(port: RemotePlayerPort) {
        if (player !== port) return
        player = null
        playing = null
        publish()
    }

    fun showText(port: RemoteTextPort, value: String) {
        textField = port
        typed = value
        publish()
    }

    fun leaveText(port: RemoteTextPort) {
        if (textField !== port) return
        textField = null
        typed = null
        publish()
    }

    private fun publish() {
        mutableState.value = (playing ?: TvRemoteStateV1()).copy(textInput = typed)
    }
}

/** The one board of this app; the pages write to it and the link reads it. */
internal val tvRemoteBoard = RemoteBoard()
