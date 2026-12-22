package de.juloc.jularr.tv.player

import android.view.SurfaceView
import androidx.annotation.OptIn
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.requiredSize
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Shadow
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.viewinterop.AndroidView
import androidx.media3.common.C
import androidx.media3.common.Player
import androidx.media3.common.TrackSelectionOverride
import androidx.media3.common.VideoSize
import androidx.media3.common.text.CueGroup
import androidx.media3.common.util.UnstableApi
import androidx.tv.material3.Text
import de.juloc.jularr.core.player.JularrMedia3Player

/** The id the host gives the subtitle it loads from the server, so exactly that one is drawn. */
internal const val SUBTITLE_ID = "jularr-sub"

/** The picture and the chosen subtitle. */
@OptIn(UnstableApi::class)
@Composable
internal fun PlayerVideo(
    player: JularrMedia3Player,
    subtitlesOn: Boolean,
    prefs: PlayerPrefs,
    subtitleBottom: Dp,
    onHeight: (Int) -> Unit,
) {
    val context = LocalContext.current
    val surfaceView = remember { SurfaceView(context) }
    var ratio by remember { mutableStateOf(ratioOf(player.player.videoSize)) }
    var cue by remember { mutableStateOf("") }
    val currentSubtitlesOn by rememberUpdatedState(subtitlesOn)

    DisposableEffect(player, surfaceView) {
        val listener = object : Player.Listener {
            override fun onVideoSizeChanged(videoSize: VideoSize) {
                ratio = ratioOf(videoSize)
                if (videoSize.height > 0) onHeight(videoSize.height)
            }

            override fun onCues(cueGroup: CueGroup) {
                cue = cueGroup.cues.mapNotNull { it.text }.joinToString("\n")
            }

            override fun onTracksChanged(tracks: androidx.media3.common.Tracks) = selectSubtitle(player.player, currentSubtitlesOn)

            override fun onEvents(source: Player, events: Player.Events) = keepScreenOn(surfaceView, source)
        }
        keepScreenOn(surfaceView, player.player)
        player.player.addListener(listener)
        player.player.setVideoSurfaceView(surfaceView)
        onDispose {
            player.player.removeListener(listener)
            player.player.clearVideoSurfaceView(surfaceView)
        }
    }
    LaunchedEffect(player, subtitlesOn) {
        selectSubtitle(player.player, subtitlesOn)
        if (!subtitlesOn) cue = ""
    }

    BoxWithConstraints(Modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
        val box = if (maxHeight.value > 0) maxWidth.value / maxHeight.value else ratio
        val wider = ratio > box
        val (width, height) = when {
            prefs.format == VideoFormat.STRETCH || ratio <= 0f -> maxWidth to maxHeight
            // Fit keeps the whole picture, zoom fills the screen.
            wider == (prefs.format == VideoFormat.FIT) -> maxWidth to maxWidth / ratio
            else -> maxHeight * ratio to maxHeight
        }
        AndroidView(factory = { surfaceView }, modifier = Modifier.requiredSize(width, height))
    }

    if (cue.isNotEmpty()) {
        Box(Modifier.fillMaxSize().padding(horizontal = PlayerDimens.Edge * 2), contentAlignment = Alignment.BottomCenter) {
            Text(
                cue,
                modifier = Modifier.padding(bottom = subtitleBottom),
                color = if (prefs.color == SubtitleColor.YELLOW) PlayerColors.SubtitleYellow else PlayerColors.SubtitleWhite,
                textAlign = TextAlign.Center,
                style = TextStyle(
                    fontSize = when (prefs.size) {
                        SubtitleSize.SMALL -> PlayerDimens.SubtitleSmallSp
                        SubtitleSize.MEDIUM -> PlayerDimens.SubtitleMediumSp
                        SubtitleSize.LARGE -> PlayerDimens.SubtitleLargeSp
                    }.sp,
                    shadow = Shadow(PlayerColors.SubtitleShadow, Offset(2f, 2f), blurRadius = 6f),
                ),
            )
        }
    }
}

private fun ratioOf(size: VideoSize): Float =
    if (size.width > 0 && size.height > 0) size.width * size.pixelWidthHeightRatio / size.height else 16f / 9f

/** No screen saver over a running film; a paused one lets the TV sleep. */
private fun keepScreenOn(view: SurfaceView, player: Player) {
    val running = player.playWhenReady &&
        (player.playbackState == Player.STATE_BUFFERING || player.playbackState == Player.STATE_READY)
    if (view.keepScreenOn != running) view.keepScreenOn = running
}

@OptIn(UnstableApi::class)
private fun selectSubtitle(player: Player, on: Boolean) {
    val ours = player.currentTracks.groups.firstOrNull {
        it.type == C.TRACK_TYPE_TEXT && it.getTrackFormat(0).id?.endsWith(SUBTITLE_ID) == true
    }
    val builder = player.trackSelectionParameters.buildUpon()
        .clearOverridesOfType(C.TRACK_TYPE_TEXT)
        .setTrackTypeDisabled(C.TRACK_TYPE_TEXT, !on)
    if (on && ours != null) builder.addOverride(TrackSelectionOverride(ours.mediaTrackGroup, 0))
    val wanted = builder.build()
    if (wanted != player.trackSelectionParameters) player.trackSelectionParameters = wanted
}
