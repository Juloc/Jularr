package de.juloc.jularr.phone.filter

import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material3.Icon
import androidx.compose.material3.Text
import androidx.compose.material3.minimumInteractiveComponentSize
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import de.juloc.jularr.R
import de.juloc.jularr.phone.ui.Phone
import de.juloc.jularr.phone.ui.PhoneIcons
import de.juloc.jularr.phone.ui.phoneString

/** The filters that are on: each chip removes itself, the last entry all of them. Nothing on, no line. */
@Composable
internal fun ActiveLine(chips: List<ActiveChip>, onClear: () -> Unit) {
    if (chips.isEmpty()) return
    val colors = Phone.colors
    Row(
        Modifier.fillMaxWidth().horizontalScroll(rememberScrollState()).padding(start = 16.dp, end = 16.dp, top = 6.dp),
        horizontalArrangement = Arrangement.spacedBy(8.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        chips.forEach { chip ->
            val content = if (chip.excluded) colors.error else colors.text
            val spoken = phoneString(R.string.mobile_filter_remove, chip.label)
            Row(
                Modifier.minimumInteractiveComponentSize().heightIn(min = 36.dp).clip(CircleShape)
                    .background(if (chip.excluded) withoutFill() else colors.soft)
                    .clickable(role = Role.Button, onClick = chip.remove).semantics { contentDescription = spoken }
                    .padding(start = 13.dp, end = 10.dp),
                horizontalArrangement = Arrangement.spacedBy(6.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Text(chip.label, color = content, fontSize = 14.sp, maxLines = 1, modifier = Modifier.clearAndSetSemantics {})
                Icon(PhoneIcons.Close, contentDescription = null, tint = content, modifier = Modifier.size(16.dp))
            }
        }
        Box(
            Modifier.minimumInteractiveComponentSize().heightIn(min = 36.dp).clip(CircleShape)
                .clickable(role = Role.Button, onClick = onClear).padding(horizontal = 8.dp),
            contentAlignment = Alignment.Center,
        ) {
            Text(phoneString(R.string.mobile_filter_clear_all), color = colors.muted, fontSize = 14.sp, maxLines = 1)
        }
    }
}
