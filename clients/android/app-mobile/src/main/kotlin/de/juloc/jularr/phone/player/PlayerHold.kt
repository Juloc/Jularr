package de.juloc.jularr.phone.player

import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.media3.common.PlaybackParameters
import androidx.media3.common.Player
import de.juloc.jularr.core.app.player.HoldSpeed

/** The held picture's double speed on the player; it is not the viewer's choice of speed. */
internal class PlayerHold(private val player: () -> Player) {
    var active by mutableStateOf(false)
        private set
    private val speed = HoldSpeed(
        { player().playbackParameters.speed },
        { player().playbackParameters = PlaybackParameters(it) },
    )

    fun start(): Boolean {
        if (!speed.start(player().isPlaying)) return false
        active = true
        return true
    }

    fun end() {
        speed.end()
        active = false
    }
}
