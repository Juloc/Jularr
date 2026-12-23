package de.juloc.jularr.phone.player

import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material3.Icon
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import de.juloc.jularr.phone.ui.Phone
import de.juloc.jularr.phone.ui.PhoneIcons
import de.juloc.jularr.phone.ui.PhoneSwitch
import de.juloc.jularr.phone.ui.Spinner

@Composable
internal fun PanelTitle(text: String) {
    Text(text, fontSize = 18.sp, fontWeight = FontWeight.Medium, modifier = Modifier.padding(start = 14.dp, top = 4.dp, bottom = 12.dp))
}

/** A choice or a way further: what leads it, the words, a quiet value and the tick of the chosen one. */
@Composable
internal fun PanelRow(
    text: String,
    onClick: () -> Unit,
    value: String? = null,
    checked: Boolean = false,
    icon: ImageVector? = null,
    leading: (@Composable () -> Unit)? = null,
    /** The row opens another panel. */
    opens: Boolean = false,
    /** Something for the row is still loading. */
    busy: Boolean = false,
) {
    Row(
        Modifier.fillMaxWidth().heightIn(min = 50.dp).clip(CircleShape)
            .background(if (checked) Phone.colors.soft else Color.Transparent)
            .clickable(onClick = onClick)
            .padding(horizontal = 16.dp),
        horizontalArrangement = Arrangement.spacedBy(12.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        if (icon != null) Icon(icon, contentDescription = null, modifier = Modifier.size(20.dp))
        leading?.invoke()
        Text(text, fontSize = 15.sp, modifier = Modifier.weight(1f))
        if (value != null) Text(value, color = Phone.colors.muted, fontSize = 13.sp)
        if (busy) Spinner(size = 18.dp, color = Phone.colors.text)
        if (checked) Icon(PhoneIcons.Check, contentDescription = null, modifier = Modifier.size(20.dp))
        if (opens) Icon(PhoneIcons.Chevron, contentDescription = null, tint = Phone.colors.muted, modifier = Modifier.size(18.dp))
    }
}

/** A row with an on/off switch. */
@Composable
internal fun PanelSwitch(text: String, checked: Boolean, onChange: (Boolean) -> Unit) {
    Row(
        Modifier.fillMaxWidth().heightIn(min = 50.dp).clip(CircleShape).clickable { onChange(!checked) }
            .padding(horizontal = 16.dp),
        horizontalArrangement = Arrangement.spacedBy(12.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Text(text, fontSize = 15.sp, modifier = Modifier.weight(1f))
        PhoneSwitch(checked, onChange)
    }
}

@Composable
internal fun PanelDivider() {
    Box(Modifier.padding(horizontal = 14.dp, vertical = 10.dp).fillMaxWidth().height(1.dp).background(Phone.colors.soft))
}

/** A value with minus and plus. */
@Composable
internal fun StepperRow(text: String, value: String, less: String, more: String, onStep: (Int) -> Unit) {
    Row(
        Modifier.fillMaxWidth().heightIn(min = 58.dp).padding(start = 16.dp, end = 4.dp),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(6.dp),
    ) {
        Text(text, fontSize = 15.sp, modifier = Modifier.weight(1f))
        RoundButton(
            PlayerIcons.Minus, less, { onStep(-1) }, size = 38.dp, iconSize = 20.dp,
            fill = Phone.colors.soft, tint = Phone.colors.text,
        )
        Text(value, fontSize = 15.sp, textAlign = TextAlign.Center, modifier = Modifier.width(72.dp))
        RoundButton(
            PhoneIcons.Plus, more, { onStep(1) }, size = 38.dp, iconSize = 20.dp,
            fill = Phone.colors.soft, tint = Phone.colors.text,
        )
    }
}

/** A choice among pills; the chosen one is filled. */
@Composable
internal fun ChoiceChip(text: String, selected: Boolean, onClick: () -> Unit) {
    Chip(
        text, onClick,
        fill = if (selected) Phone.colors.accent else Phone.colors.soft,
        content = if (selected) Phone.colors.onAccent else Phone.colors.text,
    )
}
