package de.juloc.jularr.phone.settings

import androidx.compose.runtime.Composable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import de.juloc.jularr.R
import de.juloc.jularr.core.api.profile.TvAccountSessionV1
import de.juloc.jularr.core.app.settings.sessionDay
import de.juloc.jularr.phone.ui.GroupLabel
import de.juloc.jularr.phone.ui.ListRow
import de.juloc.jularr.phone.ui.PhoneCard
import de.juloc.jularr.phone.ui.PhoneIcons
import de.juloc.jularr.phone.ui.SoftButton
import de.juloc.jularr.phone.ui.phoneString
import de.juloc.jularr.phone.ui.textLocale

@Composable
internal fun DevicesPage(model: SettingsViewModel, onBack: () -> Unit, onSignedOut: () -> Unit) {
    val sessions by model.sessions.collectAsState()
    var leaving by remember { mutableStateOf<TvAccountSessionV1?>(null) }
    SettingsPage(phoneString(R.string.mobile_settings_devices), onBack) {
        val all = sessions ?: return@SettingsPage LoadingCard(model)
        all.filter { it.isCurrent }.takeIf { it.isNotEmpty() }?.let { own ->
            GroupLabel(phoneString(R.string.mobile_devices_this))
            PhoneCard { own.forEach { DeviceRow(it, null) } }
        }
        all.filterNot { it.isCurrent }.takeIf { it.isNotEmpty() }?.let { others ->
            GroupLabel(phoneString(R.string.mobile_devices_others))
            PhoneCard { others.forEach { session -> DeviceRow(session) { leaving = session } } }
        }
    }
    leaving?.let { session ->
        ConfirmSheet(
            phoneString(R.string.mobile_devices_sign_out_question, deviceName(session)),
            phoneString(R.string.mobile_devices_sign_out),
            onConfirm = { model.revoke(session, onSignedOut) },
            onDismiss = { leaving = null },
        )
    }
}

@Composable
private fun deviceName(session: TvAccountSessionV1): String =
    session.deviceName ?: session.devicePlatform ?: phoneString(R.string.mobile_devices_browser)

@Composable
private fun DeviceRow(session: TvAccountSessionV1, onSignOut: (() -> Unit)?) {
    val day = sessionDay(session.createdAt, textLocale())
    ListRow(
        deviceName(session), onClick = { onSignOut?.invoke() }, icon = PhoneIcons.Device,
        subtitle = day?.let { phoneString(R.string.mobile_devices_since, it) },
    ) {
        if (onSignOut != null) SoftButton(phoneString(R.string.mobile_devices_sign_out), onSignOut)
    }
}
