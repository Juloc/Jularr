package de.juloc.jularr.tv.remote

/** The running player, as a phone reaches it. */
internal interface RemotePlayerPort {
    fun run(action: RemoteAction.Player)

    /** Ends the playback as BACK does, so the position is kept. */
    fun leave()
}

/** Where the pages say what a phone can reach on them. Main thread only. */
internal class RemoteBoard {
    var player: RemotePlayerPort? = null
        private set

    fun showPlayer(port: RemotePlayerPort) {
        player = port
    }

    fun leavePlayer(port: RemotePlayerPort) {
        if (player === port) player = null
    }
}

/** The one board of this app; the pages write to it and the link reads it. */
internal val tvRemoteBoard = RemoteBoard()
