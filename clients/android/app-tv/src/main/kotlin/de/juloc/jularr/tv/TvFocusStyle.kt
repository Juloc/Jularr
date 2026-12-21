package de.juloc.jularr.tv

import androidx.compose.foundation.border
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.drawWithContent
import androidx.compose.ui.focus.onFocusChanged
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.RectangleShape
import androidx.compose.ui.graphics.Shape
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp

@Composable
fun rememberTvFocusColor(): Color {
    val context = LocalContext.current
    return remember(context) {
        TvPlayerDesignLoader.load(context).focus
    }
}

fun Modifier.tvFocusIndication(
    focused: Boolean,
    color: Color = Color(0xFF7B61FF),
    shape: Shape = RectangleShape,
): Modifier =
    if (focused) {
        this
            .border(
                width = 3.dp,
                color = color,
                shape = shape,
            )
            .border(
                width = 6.dp,
                color = color.copy(alpha = 0.45f),
                shape = shape,
            )
    } else {
        this.border(
            width = 1.dp,
            color = Color.White.copy(alpha = 0.08f),
            shape = shape,
        )
    }

fun Modifier.reportFocus(onFocused: (Boolean) -> Unit): Modifier =
    this.onFocusChanged { onFocused(it.isFocused) }

/** The ring around whatever has the remote: a plain stroke with a gap, no glow and no shadow. */
internal object TvFocusRing {
    val Stroke = 4.dp
    val Gap = 2.dp
    const val Scale = 1.05f
}

/** Draws the focus ring outside the bounds, around a shape with [corner] radius, while [focused] is true; the state is read at draw time only. */
internal fun Modifier.tvFocusRing(color: Color, corner: Dp, focused: () -> Boolean): Modifier = drawWithContent {
    drawContent()
    if (focused()) {
        val stroke = TvFocusRing.Stroke.toPx()
        val grow = TvFocusRing.Gap.toPx() + stroke / 2
        drawRoundRect(
            color = color,
            topLeft = Offset(-grow, -grow),
            size = Size(size.width + 2 * grow, size.height + 2 * grow),
            cornerRadius = CornerRadius(corner.toPx() + grow),
            style = Stroke(stroke),
        )
    }
}
