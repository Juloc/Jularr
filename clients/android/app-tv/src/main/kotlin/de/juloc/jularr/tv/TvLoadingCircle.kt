package de.juloc.jularr.tv

import androidx.compose.animation.core.LinearEasing
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.animation.core.tween
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.size
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.unit.dp

private const val TURN_MILLIS = 1_000
private const val ARC_DEGREES = 90f

/** A turning arc for a wait of unknown length. The angle is read while drawing, so nothing recomposes per frame. */
@Composable
internal fun TvLoadingCircle(color: Color, modifier: Modifier = Modifier) {
    val angle = rememberInfiniteTransition(label = "loading").animateFloat(
        initialValue = 0f,
        targetValue = 360f,
        animationSpec = infiniteRepeatable(tween(TURN_MILLIS, easing = LinearEasing)),
        label = "angle",
    )
    Spacer(
        modifier.size(48.dp).drawBehind {
            val width = 4.dp.toPx()
            val topLeft = Offset(width / 2, width / 2)
            val arc = Size(size.width - width, size.height - width)
            drawArc(color.copy(alpha = 0.2f), 0f, 360f, false, topLeft, arc, style = Stroke(width))
            drawArc(color, angle.value, ARC_DEGREES, false, topLeft, arc, style = Stroke(width, cap = StrokeCap.Round))
        },
    )
}
