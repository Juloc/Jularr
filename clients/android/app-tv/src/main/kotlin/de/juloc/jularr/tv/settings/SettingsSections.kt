package de.juloc.jularr.tv.settings

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Check
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.KeyboardArrowDown
import androidx.compose.runtime.Composable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.tv.material3.MaterialTheme
import androidx.tv.material3.Text
import de.juloc.jularr.core.update.UpdateCheckResult
import de.juloc.jularr.tv.BuildConfig
import de.juloc.jularr.tv.R
import de.juloc.jularr.tv.TvAccent
import de.juloc.jularr.tv.TvPalette
import de.juloc.jularr.tv.TvPill
import de.juloc.jularr.tv.TvPillKind
import de.juloc.jularr.tv.TvPillTab
import de.juloc.jularr.tv.remote.RemoteSwitch
import de.juloc.jularr.tv.reportFocus
import de.juloc.jularr.tv.tvString

@Composable
internal fun AppearanceSection() {
    val context = LocalContext.current
    val theme = ThemeChoice.theme
    fun save(next: Theme) = ThemeChoice.save(context, next)
    SettingsHeading(tvString(R.string.tv_settings_mode), tvString(R.string.tv_settings_mode_description))
    Row(Modifier.padding(start = SettingsDimens.TitleInset, top = 9.dp), horizontalArrangement = Arrangement.spacedBy(4.dp)) {
        TvPillTab(tvString(R.string.tv_settings_mode_dark), selected = !theme.light, onClick = { save(theme.copy(light = false)) })
        TvPillTab(tvString(R.string.tv_settings_mode_light), selected = theme.light, onClick = { save(theme.copy(light = true)) })
    }
    SettingsHeading(
        tvString(R.string.tv_settings_accent),
        tvString(R.string.tv_settings_accent_description),
        Modifier.padding(top = SettingsDimens.GroupGap),
    )
    Row(Modifier.padding(start = SettingsDimens.TitleInset, top = 11.dp), horizontalArrangement = Arrangement.spacedBy(SettingsDimens.SwatchGap)) {
        Accents.forEach { hex -> Swatch(TvAccent.of(hex, theme.light), hex == theme.accent) { save(theme.copy(accent = hex)) } }
    }
    Box(Modifier.padding(top = SettingsDimens.GroupGap)) {
        SettingsRow(
            tvString(R.string.tv_settings_motion),
            onClick = { save(theme.copy(reducedMotion = !theme.reducedMotion)) },
            detail = tvString(R.string.tv_settings_motion_description),
            checked = theme.reducedMotion,
        )
    }
}

/** A colour to choose: the chosen one has a ring, the focused one grows. */
@Composable
private fun Swatch(colour: Color, chosen: Boolean, onClick: () -> Unit) {
    val scheme = MaterialTheme.colorScheme
    var focused by remember { mutableStateOf(false) }
    Box(
        Modifier.size(SettingsDimens.Swatch + 8.dp)
            .reportFocus { focused = it }
            .clip(CircleShape)
            .border(SettingsDimens.SwatchRing, if (chosen || focused) scheme.onSurface else Color.Transparent, CircleShape)
            .background(if (focused) scheme.onSurface.copy(alpha = 0.3f) else Color.Transparent)
            .selectable(selected = chosen, interactionSource = null, indication = null, onClick = onClick)
            .padding(4.dp),
        contentAlignment = Alignment.Center,
    ) {
        Box(Modifier.size(SettingsDimens.Swatch).clip(CircleShape).background(colour)) {}
    }
}

@Composable
internal fun AccountSection(
    name: String?,
    serverOrigin: String,
    accountCount: Int,
    sessionCount: Int?,
    onSwitchAccount: () -> Unit,
    onOpenSessions: (() -> Unit)?,
    onOpenStatistics: (() -> Unit)?,
    onSignOut: () -> Unit,
    rowModifier: (AccountRow) -> Modifier,
) {
    val scheme = MaterialTheme.colorScheme
    Row(
        Modifier.padding(start = SettingsDimens.TitleInset, bottom = 17.dp),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(16.dp),
    ) {
        Box(Modifier.size(60.dp).clip(CircleShape).background(TvPalette.accountColor(0)), contentAlignment = Alignment.Center) {
            Text(name?.trim()?.take(1)?.uppercase().orEmpty(), color = TvPalette.OnSurface, fontSize = 26.sp)
        }
        Column {
            Text(name.orEmpty(), color = scheme.onSurface, fontSize = 18.sp)
            Text(serverOrigin.substringAfter("://"), color = scheme.onSurfaceVariant, fontSize = SettingsDimens.Body)
        }
    }
    SettingsRow(
        tvString(R.string.tv_settings_switch_account),
        onSwitchAccount,
        rowModifier(AccountRow.SWITCH),
        value = if (accountCount > 0) tvString(R.string.tv_settings_accounts_here, accountCount) else null,
    )
    if (onOpenSessions != null) {
        SettingsRow(
            tvString(R.string.tv_settings_sessions),
            onOpenSessions,
            rowModifier(AccountRow.SESSIONS),
            value = sessionCount?.let { tvString(R.string.tv_settings_sessions_active, it) },
        )
    }
    if (onOpenStatistics != null) {
        SettingsRow(tvString(R.string.tv_settings_statistics), onOpenStatistics, rowModifier(AccountRow.STATISTICS))
    }
    SettingsRow(tvString(R.string.tv_profile_sign_out), onSignOut, rowModifier(AccountRow.SIGN_OUT))
}

internal enum class AccountRow { SWITCH, SESSIONS, STATISTICS, SIGN_OUT }

@Composable
internal fun UpdatesSection(
    updates: TvUpdates,
    lastChecked: String?,
    serverOrigin: String,
    onServer: () -> Unit,
    onLicences: () -> Unit,
    actionModifier: Modifier,
) {
    when (val state = updates.state) {
        is TvUpdateState.Available -> AvailableCard(state.info, updates, actionModifier)
        is TvUpdateState.Downloading -> SettingsCard(
            tvString(R.string.tv_settings_update_loading),
            if (state.totalBytes > 0) {
                tvString(R.string.tv_settings_update_progress, state.info.version, megabytes(state.bytesRead), megabytes(state.totalBytes))
            } else {
                state.info.version
            },
        ) {
            val scheme = MaterialTheme.colorScheme
            Box(Modifier.fillMaxWidth().height(SettingsDimens.Bar).clip(CircleShape).background(scheme.onSurface.copy(alpha = 0.2f))) {
                Box(Modifier.fillMaxWidth(downloadShare(state.bytesRead, state.totalBytes)).fillMaxHeight().background(scheme.onSurface))
            }
            TvPill(tvString(R.string.tv_action_cancel), updates.cancel, actionModifier, TvPillKind.Button, icon = Icons.Filled.Close)
        }
        is TvUpdateState.ReadyToInstall -> SettingsCard(
            tvString(R.string.tv_settings_update_ready),
            if (updates.canInstallPackages) null else tvString(R.string.tv_settings_update_permission),
        ) {
            TvPill(tvString(R.string.tv_update_action_install), updates.install, actionModifier, TvPillKind.Button, icon = Icons.Filled.Check)
        }
        is TvUpdateState.Failed -> SettingsCard(tvString(R.string.tv_settings_update_failed), state.message) {
            TvPill(tvString(R.string.tv_update_action_retry), updates.check, actionModifier, TvPillKind.Button)
        }
        else -> Unit
    }
    Box(Modifier.padding(top = 6.dp)) {
        SettingsRow(tvString(R.string.tv_update_toggle_automatic_checks), updates.toggleChecks, checked = updates.checksEnabled)
    }
    SettingsRow(
        tvString(R.string.tv_settings_check_now),
        updates.check,
        value = when (updates.state) {
            TvUpdateState.Checking -> tvString(R.string.tv_update_status_checking)
            TvUpdateState.UpToDate -> tvString(R.string.tv_update_status_up_to_date)
            else -> lastChecked
        },
    )
    SettingsRow(tvString(R.string.tv_settings_server), onServer, value = serverOrigin.substringAfter("://"))
    SettingsRow(tvString(R.string.tv_settings_app_version), onClick = {}, value = BuildConfig.VERSION_NAME)
    SettingsRow(tvString(R.string.tv_settings_licences), onLicences)
}

@Composable
private fun AvailableCard(info: UpdateCheckResult.UpdateAvailable, updates: TvUpdates, actionModifier: Modifier) {
    val facts = listOfNotNull(
        tvString(R.string.tv_settings_update_you_have, BuildConfig.VERSION_NAME),
        info.apkAsset.sizeBytes.takeIf { it > 0 }?.let { tvString(R.string.tv_settings_megabytes, megabytes(it)) },
        releaseNote(info.release.body),
    ).joinToString(" · ")
    SettingsCard(tvString(R.string.tv_update_available_title, info.version), facts) {
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            TvPill(tvString(R.string.tv_update_action_update_now), updates.download, actionModifier, TvPillKind.Button, icon = Icons.Filled.KeyboardArrowDown)
            TvPill(tvString(R.string.tv_update_action_later), updates.later, kind = TvPillKind.Button, icon = Icons.Filled.Close)
        }
    }
}

@Composable
internal fun PhoneSection() {
    val context = LocalContext.current
    val isAllowed by RemoteSwitch.allowed.collectAsState()
    SettingsRow(
        tvString(R.string.tv_settings_phone_allow),
        onClick = { RemoteSwitch.set(context, !isAllowed) },
        detail = tvString(R.string.tv_settings_phone_allow_description),
        checked = isAllowed,
    )
}
