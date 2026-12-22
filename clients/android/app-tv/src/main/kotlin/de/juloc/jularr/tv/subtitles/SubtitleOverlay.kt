package de.juloc.jularr.tv.subtitles

import android.graphics.Paint
import android.graphics.RectF
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Shadow
import androidx.compose.ui.graphics.StrokeJoin
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.drawscope.drawIntoCanvas
import androidx.compose.ui.graphics.nativeCanvas
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.media3.common.text.Cue
import androidx.tv.material3.Text
import de.juloc.jularr.tv.player.PlayerColors
import de.juloc.jularr.tv.player.PlayerDimens
import de.juloc.jularr.tv.tvString

/** Pictures and styled frames are laid on the picture itself: this fills the picture area. */
@Composable
internal fun SubtitlePictures(subtitles: TvSubtitles) {
    val first = subtitles.first
    val paint = remember { Paint(Paint.FILTER_BITMAP_FLAG) }
    val target = remember { RectF() }
    when (first) {
        is PictureLayer -> Canvas(Modifier.fillMaxSize()) {
            drawIntoCanvas { canvas ->
                first.cues.forEach { cue -> if (cue.place(size.width, size.height, target)) canvas.nativeCanvas.drawBitmap(cue.bitmap!!, null, target, paint) }
            }
        }
        is StyledLayer -> Canvas(Modifier.fillMaxSize()) {
            val frame = first.frame ?: return@Canvas
            val across = size.width / frame.size.width
            val down = size.height / frame.size.height
            drawIntoCanvas { canvas ->
                frame.images.forEach { image ->
                    target.set(
                        image.x * across,
                        image.y * down,
                        (image.x + image.bitmap.width) * across,
                        (image.y + image.bitmap.height) * down,
                    )
                    paint.color = image.argb
                    canvas.nativeCanvas.drawBitmap(image.bitmap, null, target, paint)
                }
            }
        }
        else -> Unit
    }
}

/** A decoded picture says its place and size as fractions of the video. */
private fun Cue.place(width: Float, height: Float, into: RectF): Boolean {
    val picture = bitmap ?: return false
    if (size == Cue.DIMEN_UNSET || position == Cue.DIMEN_UNSET || line == Cue.DIMEN_UNSET) return false
    val wide = size * width
    val high = if (bitmapHeight != Cue.DIMEN_UNSET) bitmapHeight * height else wide * picture.height / picture.width
    into.set(position * width, line * height, position * width + wide, line * height + high)
    return true
}

/**
 * The plain text lines: the first at the chosen height, the second above it or at the top of the screen.
 * [floor] is the lowest the lines may go, above the controls; [end] keeps them clear of an open panel.
 */
@Composable
internal fun SubtitleLines(subtitles: TvSubtitles, floor: Dp, end: Dp) {
    val look = subtitles.appearance
    val notice = subtitles.notice?.let { tvString(it) }
    val first = (subtitles.first as? TextLayer)?.lines.orEmpty().takeUnless { subtitles.isFirstLoading }.orEmpty()
    val second = (subtitles.second as? TextLayer)?.lines.orEmpty()
    val height = when (look.position) {
        SubtitlePosition.BOTTOM -> PlayerDimens.SubtitleBottom
        SubtitlePosition.RAISED -> PlayerDimens.SubtitleBottomRaised
        SubtitlePosition.HIGH -> PlayerDimens.SubtitleBottomHigh
    }
    val bottom = if (height > floor) height else floor
    Box(Modifier.fillMaxSize().padding(start = PlayerDimens.Edge * 2, end = PlayerDimens.Edge * 2 + end)) {
        Column(
            Modifier.align(Alignment.BottomCenter).padding(bottom = bottom),
            verticalArrangement = Arrangement.spacedBy(6.dp),
            horizontalAlignment = Alignment.CenterHorizontally,
        ) {
            if (look.secondPlace == SecondPlace.ABOVE && second.isNotEmpty()) {
                Line(second, look.secondSize, look.secondColor, look)
            }
            if (first.isNotEmpty()) Line(first, look.size, look.color, look)
            if (notice != null) Line(notice, look.size, look.color, look)
        }
        if (look.secondPlace == SecondPlace.TOP && second.isNotEmpty()) {
            Box(Modifier.align(Alignment.TopCenter).padding(top = PlayerDimens.TopEdge)) {
                Line(second, look.secondSize, look.secondColor, look)
            }
        }
    }
}

@Composable
private fun Line(text: String, size: SubtitleSize, color: SubtitleColor, look: SubtitleAppearance) {
    val style = TextStyle(
        fontSize = when (size) {
            SubtitleSize.SMALL -> PlayerDimens.SubtitleSmallSp
            SubtitleSize.MEDIUM -> PlayerDimens.SubtitleMediumSp
            SubtitleSize.LARGE -> PlayerDimens.SubtitleLargeSp
            SubtitleSize.HUGE -> PlayerDimens.SubtitleHugeSp
        }.sp,
        shadow = if (look.outline == SubtitleOutline.SHADOW) Shadow(PlayerColors.SubtitleShadow, Offset(2f, 2f), blurRadius = 6f) else null,
        textAlign = TextAlign.Center,
    )
    val back = when (look.background) {
        SubtitleBackground.OFF -> Color.Transparent
        SubtitleBackground.LIGHT -> PlayerColors.SubtitleBoxLight
        SubtitleBackground.DARK -> PlayerColors.SubtitleBoxDark
        SubtitleBackground.BLACK -> PlayerColors.SubtitleBoxBlack
    }
    Box(Modifier.background(back, RoundedCornerShape(4.dp)).padding(horizontal = 8.dp, vertical = 1.dp)) {
        if (look.outline == SubtitleOutline.OUTLINE) {
            Text(
                text,
                color = PlayerColors.SubtitleShadow,
                style = style.copy(drawStyle = Stroke(width = 7f, join = StrokeJoin.Round)),
            )
        }
        Text(
            text,
            color = when (color) {
                SubtitleColor.WHITE -> PlayerColors.SubtitleWhite
                SubtitleColor.YELLOW -> PlayerColors.SubtitleYellow
                SubtitleColor.GREY -> PlayerColors.SubtitleGrey
            },
            style = style,
        )
    }
}
