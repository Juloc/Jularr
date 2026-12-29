package de.juloc.jularr.tv.player

import android.view.SurfaceView
import androidx.annotation.OptIn
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.requiredSize
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.layout.onSizeChanged
import androidx.compose.ui.unit.IntSize
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.viewinterop.AndroidView
import androidx.media3.common.Player
import androidx.media3.common.VideoSize
import androidx.media3.common.util.UnstableApi
import de.juloc.jularr.core.player.JularrMedia3Player
import de.juloc.jularr.tv.subtitles.SubtitleLines
import de.juloc.jularr.tv.subtitles.SubtitlePictures
import de.juloc.jularr.tv.subtitles.TvSubtitles

/** The picture and the chosen subtitles. */
@OptIn(UnstableApi::class)
@Composable
internal fun PlayerVideo(
    player: JularrMedia3Player,
    subtitles: TvSubtitles,
    format: VideoFormat,
    /** The lowest the subtitle lines may go, and the room an open panel takes at the right. */
    subtitleFloor: Dp,
    subtitleEnd: Dp,
    onHeight: (Int) -> Unit,
    /** The place (0 first, 1 second) of a subtitle that is drawn faintly. */
    dimmed: Int? = null,
) {
    val context = LocalContext.current
    val surfaceView = remember { SurfaceView(context) }
    var video by remember { mutableStateOf(sizeOf(player.player.videoSize)) }
    var ratio by remember { mutableStateOf(ratioOf(player.player.videoSize)) }
    var area by remember { mutableStateOf(IntSize.Zero) }

    DisposableEffect(player, surfaceView) {
        val listener = object : Player.Listener {
            override fun onVideoSizeChanged(videoSize: VideoSize) {
                ratio = ratioOf(videoSize)
                video = sizeOf(videoSize)
                if (videoSize.height > 0) onHeight(videoSize.height)
            }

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
    // A styled track that has just loaded needs the sizes as much as a changed picture does.
    LaunchedEffect(subtitles.first, area, video) { subtitles.resize(area, video) }

    BoxWithConstraints(Modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
        val box = if (maxHeight.value > 0) maxWidth.value / maxHeight.value else ratio
        val wider = ratio > box
        val (width, height) = when {
            format == VideoFormat.STRETCH || ratio <= 0f -> maxWidth to maxHeight
            // Fit keeps the whole picture, zoom fills the screen.
            wider == (format == VideoFormat.FIT) -> maxWidth to maxWidth / ratio
            else -> maxHeight * ratio to maxHeight
        }
        AndroidView(factory = { surfaceView }, modifier = Modifier.requiredSize(width, height))
        Box(Modifier.requiredSize(width, height).onSizeChanged { area = it }) { SubtitlePictures(subtitles, subtitleEnd, dimmed) }
    }

    SubtitleLines(subtitles, area, subtitleFloor, subtitleEnd, dimmed)
}

private fun sizeOf(size: VideoSize) = IntSize(size.width, size.height)

private fun ratioOf(size: VideoSize): Float =
    if (size.width > 0 && size.height > 0) size.width * size.pixelWidthHeightRatio / size.height else 16f / 9f

/** No screen saver over a running film; a paused one lets the TV sleep. */
private fun keepScreenOn(view: SurfaceView, player: Player) {
    val running = player.playWhenReady &&
        (player.playbackState == Player.STATE_BUFFERING || player.playbackState == Player.STATE_READY)
    if (view.keepScreenOn != running) view.keepScreenOn = running
}
