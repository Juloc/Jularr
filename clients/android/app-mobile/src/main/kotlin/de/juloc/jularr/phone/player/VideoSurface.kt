package de.juloc.jularr.phone.player

import android.view.SurfaceView
import androidx.annotation.OptIn
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxScope
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.requiredSize
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Shadow
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.viewinterop.AndroidView
import androidx.media3.common.util.UnstableApi
import de.juloc.jularr.core.player.JularrMedia3Player

/** The picture, whole or filling the space. */
@OptIn(UnstableApi::class)
@Composable
internal fun VideoSurface(player: JularrMedia3Player, ratio: Float, fill: Boolean) {
    val context = LocalContext.current
    val surface = remember { SurfaceView(context) }
    DisposableEffect(player, surface) {
        player.player.setVideoSurfaceView(surface)
        onDispose { player.player.clearVideoSurfaceView(surface) }
    }
    BoxWithConstraints(Modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
        val box = if (maxHeight.value > 0) maxWidth.value / maxHeight.value else ratio
        // Fit keeps the whole picture, fill leaves no border.
        val widthBound = (ratio > box) != fill
        val width = if (widthBound) maxWidth else maxHeight * ratio
        val height = if (widthBound) maxWidth / ratio else maxHeight
        AndroidView(factory = { surface }, modifier = Modifier.requiredSize(width, height))
    }
}

/** The chosen subtitle over the picture, in the look of this phone. */
@Composable
internal fun BoxScope.Subtitles(text: String, prefs: PlayerPrefs, small: Float, bottom: Dp) {
    if (text.isEmpty()) return
    val boxed = prefs.back == SubtitleBack.BOX
    val size = when (prefs.size) {
        SubtitleSize.SMALL -> 16f
        SubtitleSize.MEDIUM -> 19f
        SubtitleSize.LARGE -> 23f
    } * small
    Box(Modifier.align(Alignment.BottomCenter).padding(start = 40.dp * small, end = 40.dp * small, bottom = bottom)) {
        Text(
            text,
            modifier = if (boxed) {
                Modifier.clip(RoundedCornerShape(4.dp)).background(PlayerShade.SubtitleBox).padding(horizontal = 8.dp, vertical = 2.dp)
            } else {
                Modifier
            },
            color = if (prefs.color == SubtitleColor.YELLOW) Color(0xFFFFE14A) else Color.White,
            textAlign = TextAlign.Center,
            style = TextStyle(
                fontSize = size.sp,
                lineHeight = (size * 1.3f).sp,
                shadow = if (boxed) null else Shadow(Color.Black, Offset(0f, 2f), blurRadius = 8f),
            ),
        )
    }
}
