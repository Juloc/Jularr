package de.juloc.jularr.tv

import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.text.PlatformTextStyle
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.LineHeightStyle
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.TextUnit
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.tv.material3.Icon
import androidx.tv.material3.MaterialTheme
import androidx.tv.material3.Text

/** Sizes of the one pill that filters, hero buttons and menu lines share. */
internal object TvPillSize {
    val Height = 32.dp

    /** Lines of a menu are a little taller and wider than the pills in a row. */
    val MenuHeight = 36.dp
    val MenuPadding = 13.dp
    val Padding = 16.dp
    val Icon = 20.dp
    val Gap = 7.dp
    val TextSize = 13.5.sp
}

/** How a pill looks while it is neither focused nor selected. */
internal enum class TvPillKind { Filter, Button, MenuLine }

/**
 * Text that sits on one centre line with an icon beside it: no font padding, and the line box is trimmed evenly
 * above and below. Marks and meta lines use it too, so every icon and text pair lines up.
 */
@Composable
internal fun tvCenteredStyle(size: TextUnit, weight: FontWeight = FontWeight.Medium): TextStyle =
    MaterialTheme.typography.labelLarge.copy(
        fontSize = size,
        lineHeight = size * 1.2f,
        fontWeight = weight,
        platformStyle = PlatformTextStyle(includeFontPadding = false),
        lineHeightStyle = LineHeightStyle(LineHeightStyle.Alignment.Center, LineHeightStyle.Trim.Both),
    )

/**
 * Filter, hero button and menu line in one shape: plain (or soft-filled for a button), selected = soft grey, focused = light fill
 * with dark text. It has no ring and changes no size when focused.
 */
@Composable
internal fun TvPill(
    text: String,
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
    kind: TvPillKind = TvPillKind.Filter,
    selected: Boolean = false,
    icon: ImageVector? = null,
    onFocused: () -> Unit = {},
    /** A mark after the text (a chevron, a check); in a line that fills its width it sits on the right edge. */
    trailingIcon: ImageVector? = null,
    /** Something small before the text, such as a flag. */
    leading: (@Composable () -> Unit)? = null,
    /** A small ring filled this far, in the text's colour, before the text. */
    ring: Float? = null,
    /** For the player, which keeps the remote's place itself: the pill looks focused without holding the focus. */
    isRemoteOn: Boolean = false,
    /** The chosen one of a few, filled light. */
    isMarked: Boolean = false,
) {
    val scheme = MaterialTheme.colorScheme
    var focused by remember { mutableStateOf(false) }
    val soft = scheme.onSurface.copy(alpha = SOFT_FILL)
    val fill = when {
        focused || isRemoteOn -> scheme.inverseSurface
        isMarked -> scheme.onSurface
        selected || kind == TvPillKind.Button -> soft
        else -> null
    }
    val content = when {
        focused || isRemoteOn -> scheme.inverseOnSurface
        isMarked -> scheme.surface
        selected || kind != TvPillKind.Filter -> scheme.onSurface
        else -> scheme.onSurfaceVariant
    }
    Row(
        modifier = modifier
            .reportFocus { hasFocus ->
                focused = hasFocus
                if (hasFocus) onFocused()
            }
            .height(if (kind == TvPillKind.MenuLine) TvPillSize.MenuHeight else TvPillSize.Height)
            .clip(CircleShape)
            .then(if (fill != null) Modifier.background(fill) else Modifier)
            .selectable(selected = selected, interactionSource = null, indication = null, onClick = onClick)
            .padding(horizontal = if (kind == TvPillKind.MenuLine) TvPillSize.MenuPadding else TvPillSize.Padding),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(TvPillSize.Gap),
    ) {
        leading?.invoke()
        if (ring != null) Canvas(Modifier.size(TvPillSize.Icon)) {
            val stroke = 2.5.dp.toPx()
            val inset = Offset(stroke / 2 + 2.dp.toPx(), stroke / 2 + 2.dp.toPx())
            val arc = Size(size.width - inset.x * 2, size.height - inset.y * 2)
            drawArc(content.copy(alpha = RING_TRACK), 0f, 360f, false, inset, arc, style = Stroke(stroke))
            drawArc(content, -90f, 360f * ring.coerceIn(0f, 1f), false, inset, arc, style = Stroke(stroke))
        }
        if (icon != null) Icon(icon, contentDescription = null, tint = content, modifier = Modifier.size(TvPillSize.Icon))
        Text(text, style = tvCenteredStyle(TvPillSize.TextSize), color = content, maxLines = 1, overflow = TextOverflow.Ellipsis)
        if (trailingIcon != null) {
            if (kind == TvPillKind.MenuLine) Spacer(Modifier.weight(1f))
            Icon(trailingIcon, contentDescription = null, tint = content, modifier = Modifier.size(TvPillSize.Icon))
        }
    }
}

/** A filter or tab pill. */
@Composable
internal fun TvPillTab(
    text: String,
    selected: Boolean,
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
    onFocused: () -> Unit = {},
    icon: ImageVector? = null,
    trailingIcon: ImageVector? = null,
) = TvPill(text, onClick, modifier, TvPillKind.Filter, selected, icon, onFocused, trailingIcon)

private const val SOFT_FILL = 0.12f
private const val RING_TRACK = 0.25f
