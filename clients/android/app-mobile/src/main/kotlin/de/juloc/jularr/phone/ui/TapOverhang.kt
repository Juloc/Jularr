package de.juloc.jularr.phone.ui

import androidx.compose.ui.Modifier
import androidx.compose.ui.layout.layout
import androidx.compose.ui.unit.Dp

/*
 * The text under a cover keeps a tall tap target without taking that room in the layout, so the space to what follows is
 * the same after one line as after two. The target hangs [below] into that space; what does not fit there reaches up
 * over the foot of the cover.
 */

/** How far the target reaches up, of [tap] pixels for [visible] pixels of text with [below] pixels free under it. */
internal fun overhangAbove(visible: Int, tap: Int, below: Int): Int = (tap - visible - below).coerceAtLeast(0)

/** Goes before the click: the node is [min] tall but only its text counts for the layout around it. */
internal fun Modifier.tapOverhang(min: Dp, below: Dp): Modifier = layout { measurable, constraints ->
    val visible = measurable.minIntrinsicHeight(constraints.maxWidth)
    val tap = maxOf(visible, min.roundToPx())
    val above = overhangAbove(visible, tap, below.roundToPx())
    val placeable = measurable.measure(constraints.copy(minHeight = tap, maxHeight = tap))
    layout(placeable.width, visible) { placeable.place(0, -above) }
}

/** Goes after the click: puts the text back where it is seen, inside the target. */
internal fun Modifier.insideOverhang(below: Dp): Modifier = layout { measurable, constraints ->
    val placeable = measurable.measure(constraints.copy(minHeight = 0))
    if (constraints.hasBoundedHeight) {
        val above = overhangAbove(placeable.height, constraints.maxHeight, below.roundToPx())
        layout(placeable.width, constraints.maxHeight) { placeable.place(0, above) }
    } else {
        layout(placeable.width, placeable.height) { placeable.place(0, 0) }
    }
}
