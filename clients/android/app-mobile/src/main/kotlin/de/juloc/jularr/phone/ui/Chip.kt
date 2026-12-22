package de.juloc.jularr.phone.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material3.Icon
import androidx.compose.material3.Text
import androidx.compose.material3.minimumInteractiveComponentSize
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.TextUnit
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp

/** A small quiet button; [choice] adds the arrow of something that opens a list. */
@Composable
internal fun Chip(
    text: String,
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
    icon: ImageVector? = null,
    flag: String? = null,
    choice: Boolean = false,
    height: Dp = 36.dp,
    textSize: TextUnit = 14.5.sp,
) {
    Row(
        modifier.minimumInteractiveComponentSize().height(height).clip(CircleShape).background(Phone.colors.soft)
            .clickable(role = Role.Button, onClick = onClick).padding(horizontal = 15.dp),
        horizontalArrangement = Arrangement.spacedBy(7.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        if (icon != null) Icon(icon, contentDescription = null, modifier = Modifier.size(19.dp))
        if (flag != null) Flag(flag)
        Text(text, fontSize = textSize, fontWeight = FontWeight.Medium, maxLines = 1)
        if (choice) Icon(PhoneIcons.Down, contentDescription = null, modifier = Modifier.size(19.dp))
    }
}
