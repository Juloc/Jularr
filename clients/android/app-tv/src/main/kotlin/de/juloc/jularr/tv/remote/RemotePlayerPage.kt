package de.juloc.jularr.tv.remote

import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.SideEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import de.juloc.jularr.core.api.playback.TvRemoteChapterV1
import de.juloc.jularr.core.api.playback.TvRemoteStateV1
import de.juloc.jularr.core.api.playback.TvRemoteTrackV1
import de.juloc.jularr.tv.player.PanelData
import de.juloc.jularr.tv.player.PanelId
import de.juloc.jularr.tv.player.PlayerEffect
import de.juloc.jularr.tv.player.PlayerLogic
import de.juloc.jularr.tv.player.PlayerMedia
import de.juloc.jularr.tv.player.PlayerPanels
import de.juloc.jularr.tv.player.RowAction
import de.juloc.jularr.tv.player.resolve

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
internal fun RemotePlayerPage(
    media: PlayerMedia,
    data: PanelData,
    isPlaying: Boolean,
    durationMs: Long,
    onEffect: (PlayerEffect) -> Unit,
    onLeave: () -> Unit,
) {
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
    val state = playerState(media, data, isPlaying, durationMs)
    SideEffect { tvRemoteBoard.showPlayer(port, state) }
    DisposableEffect(port) { onDispose { tvRemoteBoard.leavePlayer(port) } }
}

/** Tracks carry the names the panels show. */
@Composable
private fun playerState(media: PlayerMedia, data: PanelData, isPlaying: Boolean, durationMs: Long): TvRemoteStateV1 {
    val languages = (data.tracks + data.subtitles.tracks).associate { it.key to it.language }

    @Composable
    fun tracks(panel: PanelId, keyOf: (RowAction) -> String?): List<TvRemoteTrackV1> =
        PlayerPanels.rows(panel, data).filter { keyOf(it.action) != null }.map { row ->
            val key = keyOf(row.action).orEmpty()
            val name = listOfNotNull(row.label.resolve(), row.value?.resolve()).joinToString(" · ")
            TvRemoteTrackV1(key, name, twoLetterLanguage(languages[key]), row.checked)
        }

    return TvRemoteStateV1(
        screen = TvRemoteStateV1.SCREEN_PLAYER,
        title = media.title.ifBlank { null },
        subtitle = media.line.ifBlank { null },
        workId = media.workId,
        mediaAssetId = media.mediaAssetId,
        isPlaying = isPlaying,
        positionMs = data.positionMs,
        durationMs = durationMs.takeIf { it > 0 },
        speed = data.speed,
        hasPrevious = media.hasPrevious,
        hasNext = media.hasNext,
        audioTracks = tracks(PanelId.AUDIO) { (it as? RowAction.Audio)?.key },
        subtitleTracks = tracks(PanelId.SUBTITLES) { (it as? RowAction.Subtitle)?.key },
        chapters = media.chapters.map { TvRemoteChapterV1(it.startMs, PlayerLogic.ownChapterTitle(it.title)) },
    )
}
