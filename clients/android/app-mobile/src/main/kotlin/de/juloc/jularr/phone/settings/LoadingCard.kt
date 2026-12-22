package de.juloc.jularr.phone.settings

import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.runtime.Composable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import de.juloc.jularr.R
import de.juloc.jularr.phone.ui.ListRow
import de.juloc.jularr.phone.ui.PhoneCard
import de.juloc.jularr.phone.ui.PhoneIcons
import de.juloc.jularr.phone.ui.Spinner
import de.juloc.jularr.phone.ui.phoneString

/** Stands where the server's values go: waiting, or that it did not answer, with another try. */
@Composable
internal fun LoadingCard(model: SettingsViewModel) {
    val failed by model.failed.collectAsState()
    PhoneCard {
        if (failed) {
            ListRow(
                phoneString(R.string.mobile_state_offline), model::load, icon = PhoneIcons.Offline,
                subtitle = phoneString(R.string.mobile_state_retry),
            )
        } else {
            Box(Modifier.fillMaxWidth().height(168.dp), contentAlignment = Alignment.Center) { Spinner(size = 24.dp) }
        }
    }
}
