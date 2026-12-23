package de.juloc.jularr.phone.player

import androidx.annotation.OptIn
import androidx.media3.common.PlaybackException
import androidx.media3.common.PlaybackParameters
import androidx.media3.common.Player
import androidx.media3.common.Tracks
import androidx.media3.common.VideoSize
import androidx.media3.common.text.CueGroup
import androidx.media3.common.util.UnstableApi
import androidx.media3.exoplayer.ExoPlaybackException

/** What Media3 reports, told to the controller. */
@OptIn(UnstableApi::class)
internal class PlayerEvents(private val controller: PlayerController) : Player.Listener {
    override fun onIsPlayingChanged(isPlaying: Boolean) = controller.onPlayingChanged(isPlaying)

    override fun onPlaybackStateChanged(playbackState: Int) {
        if (playbackState == Player.STATE_ENDED) controller.hold.end()
        controller.onPlaybackState(playbackState)
    }

    /** Paused by anything, leaving the app included: the held speed ends. */
    override fun onPlayWhenReadyChanged(playWhenReady: Boolean, reason: Int) {
        if (!playWhenReady) controller.hold.end()
    }

    override fun onPositionDiscontinuity(oldPosition: Player.PositionInfo, newPosition: Player.PositionInfo, reason: Int) =
        controller.onJump(newPosition.positionMs)

    override fun onPlaybackParametersChanged(playbackParameters: PlaybackParameters) {
        controller.state.speed = playbackParameters.speed
    }

    override fun onVideoSizeChanged(videoSize: VideoSize) {
        if (videoSize.width > 0 && videoSize.height > 0) {
            controller.state.videoRatio = videoSize.width * videoSize.pixelWidthHeightRatio / videoSize.height
        }
    }

    override fun onCues(cueGroup: CueGroup) {
        controller.state.cue = cueGroup.cues.mapNotNull { it.text }.joinToString("\n")
    }

    override fun onTracksChanged(tracks: Tracks) = controller.onTracksChanged()

    override fun onPlayerError(error: PlaybackException) {
        val mime = (error as? ExoPlaybackException)?.rendererFormat?.sampleMimeType
        controller.onError(error.errorCode, mime)
    }
}
