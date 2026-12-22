package de.juloc.jularr.phone.settings

import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import de.juloc.jularr.BuildConfig
import de.juloc.jularr.R
import de.juloc.jularr.core.app.server.ServerOrigin
import de.juloc.jularr.core.app.settings.CheckAge
import de.juloc.jularr.core.app.settings.checkAge
import de.juloc.jularr.core.update.UpdateCheckResult
import de.juloc.jularr.phone.ui.MainButton
import de.juloc.jularr.phone.ui.Phone
import de.juloc.jularr.phone.ui.PhoneCard
import de.juloc.jularr.phone.ui.phoneString
import de.juloc.jularr.phone.ui.textLocale

private const val BYTES_PER_MB = 1_048_576.0

@Composable
internal fun checkedText(lastMillis: Long): String = when (val age = checkAge(lastMillis, System.currentTimeMillis())) {
    CheckAge.Never -> ""
    CheckAge.JustNow -> phoneString(R.string.mobile_updates_checked_now)
    is CheckAge.Minutes -> phoneString(R.string.mobile_updates_checked_minutes, age.count)
    is CheckAge.Hours -> phoneString(R.string.mobile_updates_checked_hours, age.count)
    is CheckAge.Days -> phoneString(R.string.mobile_updates_checked_days, age.count)
}

@Composable
internal fun UpdatesPage(origin: String, onBack: () -> Unit, onLicences: () -> Unit) {
    val context = LocalContext.current
    val model = UpdateModel.of(context)
    val state by model.state.collectAsState()
    val lastChecked by model.lastChecked.collectAsState()
    val automatic by model.automatic.collectAsState()
    LaunchedEffect(model) { model.checkIfDue() }
    SettingsPage(phoneString(R.string.mobile_settings_updates), onBack) {
        when (val now = state) {
            is UpdateState.Available -> UpdateCard(now.info, phoneString(R.string.mobile_updates_install)) { model.download(now.info) }
            is UpdateState.Downloading -> UpdateCard(now.info, phoneString(R.string.mobile_updates_loading, now.percent), now.percent) {}
            is UpdateState.Ready -> UpdateCard(now.info, phoneString(R.string.mobile_updates_install)) { model.install(now.file, context) }
            is UpdateState.Failed -> now.info?.let { info ->
                UpdateCard(info, phoneString(R.string.mobile_state_retry), failed = true) { model.download(info) }
            }
            else -> Unit
        }
        PhoneCard {
            SwitchRow(phoneString(R.string.mobile_updates_automatic), automatic, model::setAutomatic)
            val status = when {
                state is UpdateState.Checking -> phoneString(R.string.mobile_updates_checking)
                state is UpdateState.UpToDate -> phoneString(R.string.mobile_updates_current)
                (state as? UpdateState.Failed)?.let { it.info == null } == true -> phoneString(R.string.mobile_updates_failed)
                else -> checkedText(lastChecked)
            }
            ValueRow(phoneString(R.string.mobile_updates_check), status, model::check)
        }
        PhoneCard {
            ValueRow(phoneString(R.string.mobile_updates_server), ServerOrigin.display(origin), {})
            ValueRow(phoneString(R.string.mobile_updates_version), BuildConfig.VERSION_NAME, {})
            ValueRow(phoneString(R.string.mobile_updates_licences), null, onLicences)
        }
    }
}

@Composable
private fun UpdateCard(
    info: UpdateCheckResult.UpdateAvailable,
    button: String,
    percent: Int? = null,
    failed: Boolean = false,
    onClick: () -> Unit,
) {
    PhoneCard {
        Column(Modifier.padding(horizontal = 16.dp, vertical = 11.dp)) {
            Text(phoneString(R.string.mobile_updates_available, info.version), fontSize = 17.sp, fontWeight = FontWeight.Medium)
            val size = "%.0f".format(textLocale(), info.apkAsset.sizeBytes / BYTES_PER_MB)
            Text(
                if (failed) phoneString(R.string.mobile_updates_failed)
                else phoneString(R.string.mobile_updates_have, BuildConfig.VERSION_NAME, size),
                color = if (failed) Phone.colors.error else Phone.colors.muted, fontSize = 13.sp,
                modifier = Modifier.padding(top = 3.dp, bottom = 12.dp),
            )
            if (percent != null) {
                LinearProgressIndicator(progress = { percent / 100f }, modifier = Modifier.fillMaxWidth().padding(bottom = 10.dp))
            }
            MainButton(button, onClick, Modifier.fillMaxWidth(), enabled = percent == null)
        }
    }
}
