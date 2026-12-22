package de.juloc.jularr.phone.remote

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.material3.Icon
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import de.juloc.jularr.R
import de.juloc.jularr.phone.player.RoundButton
import de.juloc.jularr.phone.ui.Phone
import de.juloc.jularr.phone.ui.PhoneIcons
import de.juloc.jularr.phone.ui.phoneString

/** [tabs] stand beside the name in landscape, where height is short. */
@Composable
internal fun RemoteHeader(name: String, onClose: () -> Unit, onSwitch: () -> Unit, tabs: (@Composable () -> Unit)? = null) {
    Row(
        Modifier.fillMaxWidth().padding(start = 8.dp, end = 8.dp, top = 6.dp, bottom = 14.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        RoundButton(PhoneIcons.Down, phoneString(R.string.mobile_remote_close), onClose, iconSize = 24.dp, tint = Phone.colors.text)
        Row(
            Modifier.weight(1f),
            horizontalArrangement = Arrangement.spacedBy(9.dp, Alignment.CenterHorizontally),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Icon(PhoneIcons.Tv, contentDescription = null, modifier = Modifier.size(24.dp))
            Text(name, fontSize = 15.5.sp, fontWeight = FontWeight.Medium, maxLines = 1, overflow = TextOverflow.Ellipsis)
        }
        tabs?.invoke()
        RoundButton(PhoneIcons.More, phoneString(R.string.mobile_remote_switch), onSwitch, iconSize = 24.dp, tint = Phone.colors.text)
    }
}
