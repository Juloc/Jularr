package de.juloc.jularr.phone.nav

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material3.Icon
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import de.juloc.jularr.R
import de.juloc.jularr.phone.ui.Phone
import de.juloc.jularr.phone.ui.PhoneIcons
import de.juloc.jularr.phone.ui.phoneString

private object TabBarDimens {
    val Height = 64.dp
    val PillWidth = 60.dp
    val PillHeight = 32.dp
}

@Composable
internal fun TabBar(selected: Tab, onSelect: (Tab) -> Unit) {
    val colors = Phone.colors
    Row(
        Modifier.fillMaxWidth().background(colors.background).navigationBarsPadding().heightIn(min = TabBarDimens.Height)
            .padding(start = 12.dp, end = 12.dp, top = 8.dp, bottom = 4.dp),
    ) {
        Tab.entries.forEach { tab ->
            val (icon, label) = when (tab) {
                Tab.HOME -> PhoneIcons.Home to R.string.mobile_tab_home
                Tab.SEARCH -> PhoneIcons.Search to R.string.mobile_tab_search
                Tab.LIBRARY -> PhoneIcons.Library to R.string.mobile_tab_library
                Tab.WATCHLIST -> PhoneIcons.Heart to R.string.mobile_tab_watchlist
            }
            val on = tab == selected
            val color = if (on) colors.text else colors.muted
            Column(
                Modifier.weight(1f).selectable(on, interactionSource = null, indication = null, role = Role.Tab) { onSelect(tab) },
                horizontalAlignment = Alignment.CenterHorizontally,
                verticalArrangement = Arrangement.spacedBy(4.dp),
            ) {
                Box(
                    Modifier.size(TabBarDimens.PillWidth, TabBarDimens.PillHeight).clip(CircleShape)
                        .background(if (on) colors.soft else Color.Transparent),
                    contentAlignment = Alignment.Center,
                ) {
                    Icon(icon, contentDescription = null, tint = color, modifier = Modifier.size(24.dp))
                }
                Text(phoneString(label), color = color, fontSize = 12.sp, fontWeight = FontWeight.Medium, maxLines = 1)
            }
        }
    }
}
