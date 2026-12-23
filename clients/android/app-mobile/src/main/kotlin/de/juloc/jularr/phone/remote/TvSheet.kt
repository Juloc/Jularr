package de.juloc.jularr.phone.remote

import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Icon
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import de.juloc.jularr.R
import de.juloc.jularr.core.app.remote.TvAvailability
import de.juloc.jularr.core.app.remote.availabilityOf
import de.juloc.jularr.phone.ui.BottomSheet
import de.juloc.jularr.phone.ui.Phone
import de.juloc.jularr.phone.ui.PhoneIcons
import de.juloc.jularr.phone.ui.phoneString

/** The list of the account's TVs. With [onThisPhone] it asks where to play, without it only switches the steered TV. */
@Composable
internal fun TvSheet(
    remote: RemoteHolder,
    onDismiss: () -> Unit,
    onPick: (tvId: String) -> Unit,
    onThisPhone: (() -> Unit)? = null,
) {
    val session by remote.session.collectAsState()
    LaunchedEffect(Unit) { remote.refresh() }
    val ready = session.tvs.filter { availabilityOf(it) == TvAvailability.Ready }
    val marked = (ready.firstOrNull { it.id == session.lastSteeredId } ?: ready.firstOrNull())?.id
    BottomSheet(onDismiss) {
        Column(Modifier.verticalScroll(rememberScrollState())) {
            if (onThisPhone != null) {
                Text(
                    phoneString(R.string.mobile_remote_play_on), fontSize = 18.sp, fontWeight = FontWeight.Medium,
                    modifier = Modifier.padding(start = 14.dp, top = 4.dp, bottom = 12.dp),
                )
                TvRow(PhoneIcons.Device, phoneString(R.string.mobile_remote_this_phone)) {
                    onDismiss()
                    onThisPhone()
                }
            }
            session.tvs.forEach { tv ->
                key(tv.id) {
                    val availability = availabilityOf(tv)
                    val note = phoneString(
                        when (availability) {
                            TvAvailability.Ready -> R.string.mobile_remote_ready
                            TvAvailability.NotOpen -> R.string.mobile_remote_not_open
                            TvAvailability.TurnedOff -> R.string.mobile_remote_turned_off
                        },
                    )
                    TvRow(PhoneIcons.Tv, tv.name, note, marked = tv.id == marked, enabled = availability == TvAvailability.Ready) {
                        onDismiss()
                        onPick(tv.id)
                    }
                }
            }
        }
    }
}

@Composable
private fun TvRow(
    icon: ImageVector,
    name: String,
    note: String? = null,
    marked: Boolean = false,
    enabled: Boolean = true,
    onClick: () -> Unit,
) {
    Row(
        Modifier.fillMaxWidth().heightIn(min = 50.dp).clip(CircleShape)
            .background(if (marked) Phone.colors.soft else Color.Transparent)
            .clickable(enabled = enabled, role = Role.Button, onClick = onClick)
            .alpha(if (enabled) 1f else 0.5f)
            .padding(horizontal = 16.dp, vertical = 7.dp),
        horizontalArrangement = Arrangement.spacedBy(12.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Icon(icon, contentDescription = null, modifier = Modifier.size(20.dp))
        Column {
            Text(name, fontSize = 15.sp)
            if (note != null) Text(note, color = Phone.colors.muted, fontSize = 13.sp, modifier = Modifier.padding(top = 3.dp))
        }
    }
}
