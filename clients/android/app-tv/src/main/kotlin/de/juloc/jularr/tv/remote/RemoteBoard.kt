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

/** Where the pages say what they show and what a phone can reach on them. Main thread only. */
internal class RemoteBoard {
    var player: RemotePlayerPort? = null
        private set
    private var playing: TvRemoteStateV1? = null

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

    private fun publish() {
        mutableState.value = playing ?: TvRemoteStateV1()
    }
}

/** The one board of this app; the pages write to it and the link reads it. */
internal val tvRemoteBoard = RemoteBoard()
