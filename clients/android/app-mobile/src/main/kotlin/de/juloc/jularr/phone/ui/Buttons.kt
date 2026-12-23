package de.juloc.jularr.phone.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.indication
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.sizeIn
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material3.Icon
import androidx.compose.material3.Text
import androidx.compose.material3.minimumInteractiveComponentSize
import androidx.compose.material3.ripple
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp

/** A pill of a row of choices; the chosen one is filled quietly. */
@Composable
internal fun Pill(
    text: String,
    selected: Boolean,
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
    /** Adds the arrow of something that opens a list. */
    choice: Boolean = false,
) {
    val touch = remember { MutableInteractionSource() }
    // The whole 48 dp are the target themselves: a target that is only widened loses to whatever lies beneath it.
    Box(
        modifier.selectable(selected, touch, indication = null, role = Role.Tab, onClick = onClick)
            .sizeIn(minWidth = 48.dp, minHeight = 48.dp),
        contentAlignment = Alignment.Center,
    ) {
        Row(
            Modifier.height(36.dp).clip(CircleShape)
                .background(if (selected) Phone.colors.soft else Color.Transparent)
                .indication(touch, ripple())
                .padding(horizontal = 15.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Text(text, fontSize = 14.5.sp, fontWeight = FontWeight.Medium, maxLines = 1)
            if (choice) Icon(PhoneIcons.Down, contentDescription = null, modifier = Modifier.padding(start = 6.dp).size(19.dp))
        }
    }
}

@Composable
internal fun MainButton(
    text: String,
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
    icon: ImageVector? = null,
    enabled: Boolean = true,
    /** Something other than an icon before the text: a flag or a running mark. */
    leading: (@Composable () -> Unit)? = null,
) = FilledButton(text, onClick, modifier, icon, enabled, Phone.colors.accent, Phone.colors.onAccent, leading)

@Composable
internal fun SoftButton(
    text: String,
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
    icon: ImageVector? = null,
    enabled: Boolean = true,
    /** Something other than an icon before the text: a flag or a running mark. */
    leading: (@Composable () -> Unit)? = null,
) = FilledButton(text, onClick, modifier, icon, enabled, Phone.colors.soft, Phone.colors.text, leading)

@Composable
private fun FilledButton(
    text: String,
    onClick: () -> Unit,
    modifier: Modifier,
    icon: ImageVector?,
    enabled: Boolean,
    fill: Color,
    content: Color,
    leading: (@Composable () -> Unit)?,
) {
    Row(
        modifier.minimumInteractiveComponentSize().height(46.dp)
            // Always a layer: Modifier.alpha(1f) adds nothing, so the chain would change its shape when enabled flips and
            // the fill could be lost.
            .graphicsLayer { alpha = if (enabled) 1f else 0.6f }
            .clip(CircleShape).background(fill)
            .clickable(enabled = enabled, role = Role.Button, onClick = onClick)
            .padding(horizontal = if (leading == null) 26.dp else 14.dp),
        horizontalArrangement = Arrangement.spacedBy(9.dp, Alignment.CenterHorizontally),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        leading?.invoke()
        if (icon != null) Icon(icon, contentDescription = null, tint = content, modifier = Modifier.size(21.dp))
        Text(text, color = content, fontSize = 15.5.sp, fontWeight = FontWeight.Medium, textAlign = TextAlign.Center, maxLines = 1)
    }
}
