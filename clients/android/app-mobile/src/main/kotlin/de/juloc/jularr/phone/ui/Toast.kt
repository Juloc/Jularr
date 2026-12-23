package de.juloc.jularr.phone.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material3.Icon
import androidx.compose.material3.Text
import androidx.compose.material3.minimumInteractiveComponentSize
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.shadow
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.semantics.LiveRegionMode
import androidx.compose.ui.semantics.liveRegion
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp

/** The line above the tab bar: something did not work, maybe with one way on. */
@Composable
internal fun ToastLine(
    text: String,
    modifier: Modifier = Modifier,
    icon: ImageVector = PhoneIcons.Error,
    action: String? = null,
    onAction: () -> Unit = {},
) {
    Row(
        modifier.widthIn(max = 440.dp).fillMaxWidth().padding(horizontal = 16.dp, vertical = 12.dp).shadow(8.dp, CircleShape)
            .clip(CircleShape).background(Phone.colors.high).heightIn(min = 50.dp).padding(horizontal = 20.dp)
            .semantics { liveRegion = LiveRegionMode.Polite },
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(12.dp),
    ) {
        Icon(icon, contentDescription = null, modifier = Modifier.size(22.dp))
        Text(text, fontSize = 14.5.sp, modifier = Modifier.weight(1f))
        if (action != null) {
            Text(
                action, fontSize = 14.5.sp, fontWeight = FontWeight.Medium,
                modifier = Modifier.minimumInteractiveComponentSize().clickable(onClick = onAction),
            )
        }
    }
}
