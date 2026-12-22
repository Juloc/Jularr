package de.juloc.jularr.phone.ui

import androidx.compose.animation.core.LinearEasing
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.animation.core.tween
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.selection.toggleable
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material3.Text
import androidx.compose.material3.minimumInteractiveComponentSize
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp

@Composable
internal fun PhoneSwitch(checked: Boolean, onCheckedChange: (Boolean) -> Unit, modifier: Modifier = Modifier) {
    val colors = Phone.colors
    Box(
        modifier.minimumInteractiveComponentSize().size(46.dp, 28.dp).clip(CircleShape)
            .background(if (checked) colors.accent else colors.high)
            .toggleable(checked, role = Role.Switch, onValueChange = onCheckedChange),
    ) {
        Box(
            Modifier.offset(x = if (checked) 22.dp else 4.dp, y = 4.dp).size(20.dp).clip(CircleShape)
                .background(if (checked) colors.onAccent else colors.muted),
        )
    }
}

/** One of a few choices side by side. */
@Composable
internal fun SegmentedChoice(options: List<String>, selected: Int, onSelect: (Int) -> Unit, modifier: Modifier = Modifier) {
    Row(modifier.fillMaxWidth().clip(CircleShape).background(Phone.colors.surface).padding(4.dp)) {
        options.forEachIndexed { index, option ->
            Box(
                Modifier.weight(1f).height(38.dp).clip(CircleShape)
                    .background(if (index == selected) Phone.colors.soft else Color.Transparent)
                    .selectable(index == selected, role = Role.RadioButton) { onSelect(index) },
                contentAlignment = Alignment.Center,
            ) {
                Text(
                    option, fontSize = 14.5.sp, fontWeight = FontWeight.Medium, maxLines = 1,
                    color = if (index == selected) Phone.colors.text else Phone.colors.muted,
                )
            }
        }
    }
}

@Composable
internal fun Spinner(modifier: Modifier = Modifier, size: Dp = 18.dp, color: Color = Phone.colors.muted) {
    val turn by rememberInfiniteTransition(label = "spinner")
        .animateFloat(0f, 360f, infiniteRepeatable(tween(900, easing = LinearEasing)), label = "turn")
    Canvas(modifier.size(size)) {
        val stroke = 2.2.dp.toPx()
        val inset = stroke / 2
        val arc = androidx.compose.ui.geometry.Size(this.size.width - stroke, this.size.height - stroke)
        val at = androidx.compose.ui.geometry.Offset(inset, inset)
        drawArc(color.copy(alpha = 0.28f), 0f, 360f, false, at, arc, style = Stroke(stroke))
        drawArc(color, turn - 90f, 90f, false, at, arc, style = Stroke(stroke, cap = StrokeCap.Round))
    }
}
