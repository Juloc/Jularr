package de.juloc.jularr.tv.subtitles

import android.graphics.Paint
import android.graphics.RectF
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Shadow
import androidx.compose.ui.graphics.StrokeJoin
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.drawscope.drawIntoCanvas
import androidx.compose.ui.graphics.nativeCanvas
import androidx.compose.ui.layout.Layout
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.IntSize
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.media3.common.text.Cue
import androidx.tv.material3.Text
import de.juloc.jularr.tv.player.PlayerColors
import de.juloc.jularr.tv.player.PlayerDimens
import de.juloc.jularr.tv.tvString

/**
 * Pictures and styled frames are laid on the picture itself: this fills the picture area. An open panel of width [end]
 * moves the drawing, unscaled, into the middle of what stays visible.
 */
@Composable
internal fun SubtitlePictures(subtitles: TvSubtitles, end: Dp, dimmed: Int?) {
    val first = subtitles.first
    val paint = remember { Paint(Paint.FILTER_BITMAP_FLAG) }
    val target = remember { RectF() }
    // Only the first is ever a picture or styled.
    val drawing = Modifier.fillMaxSize().offset(x = -end / 2).alpha(strength(dimmed, 0))
    when (first) {
        is PictureLayer -> Canvas(drawing) {
            drawIntoCanvas { canvas ->
                first.cues.forEach { cue -> if (cue.place(size.width, size.height, target)) canvas.nativeCanvas.drawBitmap(cue.bitmap!!, null, target, paint) }
            }
        }
        is StyledLayer -> Canvas(drawing) {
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
internal fun SubtitleLines(subtitles: TvSubtitles, area: IntSize, floor: Dp, end: Dp, dimmed: Int?) {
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
    val above = second.takeIf { look.secondPlace == SecondPlace.ABOVE }.orEmpty()
    val secondLine = remember { SecondLinePlace() }
    val drawn = subtitles.first
    val rect = remember { RectF() }
    val sides = Modifier.fillMaxSize().padding(start = PlayerDimens.Edge * 2, end = PlayerDimens.Edge * 2 + end)
    Layout(
        content = {
            Column(
                Modifier.alpha(strength(dimmed, 0)),
                verticalArrangement = Arrangement.spacedBy(6.dp),
                horizontalAlignment = Alignment.CenterHorizontally,
            ) {
                if (first.isNotEmpty()) Line(first, look.size, look.color, look)
                if (notice != null) Line(notice, look.size, look.color, look)
            }
            if (above.isNotEmpty()) Line(above, look.secondSize, look.secondColor, look, Modifier.alpha(strength(dimmed, 1)))
        },
        modifier = sides,
    ) { measurables, constraints ->
        val placed = measurables.map { it.measure(constraints.copy(minWidth = 0, minHeight = 0)) }
        val height = constraints.maxHeight
        val base = bottom.roundToPx()
        val lines = placed[0]
        // The picture is centred on the screen and may be smaller than it, or larger.
        val drawnTop = lowerTextTop(spans(drawn, area, rect), area.height.toFloat())
            ?.let { ((height + area.height) / 2f - it).toInt() }
        val textTop = if (lines.height > 0) base + lines.height else null
        val secondBottom = secondLine.of(above, base, listOfNotNull(textTop, drawnTop).maxOrNull(), 6.dp.roundToPx(), height / 2)
        layout(constraints.maxWidth, height) {
            lines.place((constraints.maxWidth - lines.width) / 2, height - base - lines.height)
            placed.getOrNull(1)?.let { it.place((constraints.maxWidth - it.width) / 2, height - secondBottom - it.height) }
        }
    }
    if (look.secondPlace == SecondPlace.TOP && second.isNotEmpty()) {
        Box(sides) {
            Box(Modifier.align(Alignment.TopCenter).padding(top = PlayerDimens.TopEdge).alpha(strength(dimmed, 1))) {
                Line(second, look.secondSize, look.secondColor, look)
            }
        }
    }
}

private const val DIMMED = 0.4f

private fun strength(dimmed: Int?, slot: Int) = if (dimmed == slot) DIMMED else 1f

/** What a drawn first subtitle covers of the picture [area]; empty for plain text, which is measured as laid out. */
private fun spans(layer: SubtitleLayer?, area: IntSize, rect: RectF): List<Span> = when (layer) {
    is PictureLayer -> layer.cues.mapNotNull { cue ->
        if (cue.place(area.width.toFloat(), area.height.toFloat(), rect)) Span(rect.top, rect.bottom) else null
    }
    is StyledLayer -> layer.frame?.let { frame ->
        val down = area.height.toFloat() / frame.size.height
        frame.images.map { Span(it.y * down, (it.y + it.bitmap.height) * down) }
    }.orEmpty()
    else -> emptyList()
}

@Composable
private fun Line(text: String, size: SubtitleSize, color: SubtitleColor, look: SubtitleAppearance, modifier: Modifier = Modifier) {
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
    Box(modifier.background(back, RoundedCornerShape(4.dp)).padding(horizontal = 8.dp, vertical = 1.dp)) {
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
