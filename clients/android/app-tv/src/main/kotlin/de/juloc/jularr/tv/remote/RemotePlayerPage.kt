package de.juloc.jularr.tv.remote

import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.SideEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import de.juloc.jularr.tv.player.PanelData
import de.juloc.jularr.tv.player.PlayerEffect
import de.juloc.jularr.tv.player.RowAction

/** The same steps the player's own panels and keys take, so choices are saved the same way. */
internal fun playerEffect(action: RemoteAction.Player, subtitleKeys: List<String>): PlayerEffect? = when (action) {
    RemoteAction.Play -> PlayerEffect.Play
    RemoteAction.Pause -> PlayerEffect.Pause
    is RemoteAction.SeekTo -> PlayerEffect.SeekTo(action.positionMs)
    RemoteAction.Previous -> PlayerEffect.PreviousEpisode
    RemoteAction.Next -> PlayerEffect.NextEpisode
    is RemoteAction.Audio -> PlayerEffect.Activate(RowAction.Audio(action.key))
    is RemoteAction.Subtitle ->
        if (action.key == null || action.key in subtitleKeys) PlayerEffect.Activate(RowAction.Subtitle(action.key)) else null
}

/** What the running player offers to a phone. */
@Composable
internal fun RemotePlayerPage(data: PanelData, onEffect: (PlayerEffect) -> Unit, onLeave: () -> Unit) {
    val keys by rememberUpdatedState(data.subtitles.tracks.map { it.key })
    val effect by rememberUpdatedState(onEffect)
    val leave by rememberUpdatedState(onLeave)
    val port = remember {
        object : RemotePlayerPort {
            override fun run(action: RemoteAction.Player) {
                playerEffect(action, keys)?.let(effect)
            }

            override fun leave() = leave.invoke()
        }
    }
    SideEffect { tvRemoteBoard.showPlayer(port) }
    DisposableEffect(port) { onDispose { tvRemoteBoard.leavePlayer(port) } }
}
