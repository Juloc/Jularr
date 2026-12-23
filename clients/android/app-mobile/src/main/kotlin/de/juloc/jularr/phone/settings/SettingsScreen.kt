package de.juloc.jularr.phone.settings

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.padding
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import de.juloc.jularr.BuildConfig
import de.juloc.jularr.R
import de.juloc.jularr.core.app.media.LanguageCode
import de.juloc.jularr.core.app.server.ServerOrigin
import de.juloc.jularr.core.app.session.avatarLetter
import de.juloc.jularr.phone.nav.SettingsSection
import de.juloc.jularr.phone.session.CurrentAccount
import de.juloc.jularr.phone.ui.Avatar
import de.juloc.jularr.phone.ui.Phone
import de.juloc.jularr.phone.ui.PhoneCard
import de.juloc.jularr.phone.ui.PhoneIcons
import de.juloc.jularr.phone.ui.Pill
import de.juloc.jularr.phone.ui.ThemeChoice
import de.juloc.jularr.phone.ui.accountColor
import de.juloc.jularr.phone.ui.phoneString

/** The settings' first page: the account, the pages under it and signing out. */
@Composable
internal fun SettingsScreen(
    account: CurrentAccount,
    onBack: () -> Unit,
    onOpen: (SettingsSection) -> Unit,
    onSwitchAccount: () -> Unit,
    onSignOut: () -> Unit,
) {
    val model = account.pages.settings()
    val preferences by model.preferences.collectAsState()
    val sessions by model.sessions.collectAsState()
    val updates = UpdateModel.of(LocalContext.current)
    val update by updates.state.collectAsState()
    var leaving by rememberSaveable { mutableStateOf(false) }
    LaunchedEffect(model) {
        model.load()
        updates.checkIfDue()
    }
    SettingsPage(phoneString(R.string.mobile_settings_title), onBack) {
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
            ValueRow(
                phoneString(R.string.mobile_settings_appearance), phoneString(modeName(ThemeChoice.look.mode)),
                { onOpen(SettingsSection.APPEARANCE) }, icon = PhoneIcons.Look,
            )
            ValueRow(
                phoneString(R.string.mobile_settings_playback), null, { onOpen(SettingsSection.PLAYBACK) },
                icon = PhoneIcons.Play,
            )
            val language = preferences?.audioLanguage?.let(LanguageCode::of)
            ValueRow(
                phoneString(R.string.mobile_settings_languages), null, { onOpen(SettingsSection.LANGUAGES) },
                icon = PhoneIcons.Subtitles, leading = flagFor(language),
            )
        }
        PhoneCard {
            ValueRow(
                phoneString(R.string.mobile_settings_devices),
                sessions?.let { phoneString(R.string.mobile_devices_active, it.size) },
                { onOpen(SettingsSection.DEVICES) }, icon = PhoneIcons.Devices,
            )
            ValueRow(
                phoneString(R.string.mobile_settings_statistics), null, { onOpen(SettingsSection.STATISTICS) },
                icon = PhoneIcons.Statistics,
            )
            val fresh = update is UpdateState.Available || update is UpdateState.Ready
            ValueRow(
                phoneString(R.string.mobile_settings_updates), if (fresh) phoneString(R.string.mobile_updates_new) else null,
                { onOpen(SettingsSection.UPDATES) }, icon = PhoneIcons.Update,
            )
        }
        PhoneCard {
            ValueRow(phoneString(R.string.mobile_settings_sign_out), null, { leaving = true }, icon = PhoneIcons.SignOut)
        }
        Text(
            "Jularr ${BuildConfig.VERSION_NAME}", color = Phone.colors.muted, fontSize = 13.sp,
            modifier = Modifier.padding(start = 4.dp),
        )
    }
    if (leaving) {
        ConfirmSheet(
            phoneString(R.string.mobile_settings_sign_out_question),
            phoneString(R.string.mobile_settings_sign_out),
            onConfirm = onSignOut,
            onDismiss = { leaving = false },
        )
    }
}
