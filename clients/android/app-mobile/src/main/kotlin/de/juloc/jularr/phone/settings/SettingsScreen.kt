package de.juloc.jularr.phone.settings

import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Icon
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import de.juloc.jularr.R
import de.juloc.jularr.core.app.server.ServerOrigin
import de.juloc.jularr.core.app.session.avatarLetter
import de.juloc.jularr.phone.session.CurrentAccount
import de.juloc.jularr.phone.ui.Avatar
import de.juloc.jularr.phone.ui.ListRow
import de.juloc.jularr.phone.ui.Phone
import de.juloc.jularr.phone.ui.PhoneCard
import de.juloc.jularr.phone.ui.PhoneIcons
import de.juloc.jularr.phone.ui.Pill
import de.juloc.jularr.phone.ui.accountColor
import de.juloc.jularr.phone.ui.phoneString

/** The account with "switch" and "sign out"; the other settings are a later step. */
@Composable
internal fun SettingsScreen(account: CurrentAccount, onBack: () -> Unit, onSwitchAccount: () -> Unit, onSignOut: () -> Unit) {
    Column(Modifier.fillMaxSize().statusBarsPadding().navigationBarsPadding().verticalScroll(rememberScrollState())) {
        Row(
            Modifier.padding(start = 8.dp, top = 8.dp, end = 16.dp, bottom = 8.dp),
            horizontalArrangement = Arrangement.spacedBy(6.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            val back = phoneString(R.string.mobile_back)
            Box(Modifier.size(48.dp).clip(CircleShape).clickable(onClick = onBack), contentAlignment = Alignment.Center) {
                Icon(PhoneIcons.Back, contentDescription = back)
            }
            Text(phoneString(R.string.mobile_settings_title), fontSize = 20.sp, fontWeight = FontWeight.Medium)
        }
        Column(Modifier.padding(horizontal = 16.dp, vertical = 8.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
            PhoneCard {
                Row(
                    Modifier.padding(horizontal = 16.dp, vertical = 9.dp),
                    horizontalArrangement = Arrangement.spacedBy(14.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Avatar(avatarLetter(account.name), accountColor(account.colorIndex), 52.dp, 22.sp)
                    Column(Modifier.weight(1f)) {
                        Text(account.name, fontSize = 17.sp, fontWeight = FontWeight.Medium)
                        Text(ServerOrigin.display(account.origin), color = Phone.colors.muted, fontSize = 13.sp)
                    }
                    Pill(phoneString(R.string.mobile_settings_switch), true, onSwitchAccount)
                }
            }
            PhoneCard {
                ListRow(phoneString(R.string.mobile_settings_sign_out), onSignOut, icon = PhoneIcons.SignOut)
            }
        }
    }
}
