package de.juloc.jularr.tv.settings

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.runtime.withFrameNanos
import androidx.compose.ui.Modifier
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.tv.material3.MaterialTheme
import androidx.tv.material3.Text
import de.juloc.jularr.core.api.AppApiException
import de.juloc.jularr.core.api.profile.TvAccountSessionV1
import de.juloc.jularr.core.api.profile.TvV1ProfileClient
import de.juloc.jularr.tv.R
import de.juloc.jularr.tv.TvLoadingCircle
import de.juloc.jularr.tv.TvPill
import de.juloc.jularr.tv.TvPillKind
import de.juloc.jularr.tv.TvTexts
import de.juloc.jularr.tv.search.SearchDimens
import de.juloc.jularr.tv.tvString
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.launch
import java.util.UUID

/** The account's signed-in devices: the list on the left, the focused one explained on the right. Signing one out asks once. */
@Composable
internal fun TvSessionsScreen(
    api: TvV1ProfileClient,
    canManageSessions: Boolean,
    onUnauthorized: () -> Unit,
) {
    var sessions by remember(api) { mutableStateOf<List<TvAccountSessionV1>?>(null) }
    var failed by remember(api) { mutableStateOf(false) }
    var reload by remember(api) { mutableIntStateOf(0) }
    var focused by remember(api) { mutableStateOf<UUID?>(null) }
    var confirmation by remember(api) { mutableStateOf(Confirmation<UUID>()) }
    val scope = rememberCoroutineScope()
    val first = remember { FocusRequester() }
    val rows = remember { mutableMapOf<UUID, FocusRequester>() }

    LaunchedEffect(api, reload) {
        try {
            val loaded = api.sessions().sortedByDescending { it.isCurrent }
            sessions = loaded
            failed = false
        } catch (cancel: CancellationException) {
            throw cancel
        } catch (failure: AppApiException) {
            if (failure.statusCode == 401) onUnauthorized() else failed = true
        } catch (_: Exception) {
            failed = true
        }
        withFrameNanos { }
        runCatching { first.requestFocus() }
    }

    fun end(id: UUID) {
        scope.launch {
            try {
                check(!api.revokeSession(id))
                reload++
            } catch (cancel: CancellationException) {
                throw cancel
            } catch (failure: AppApiException) {
                if (failure.statusCode == 401) onUnauthorized() else failed = true
            } catch (_: Exception) {
                failed = true
            }
        }
    }

    val scheme = MaterialTheme.colorScheme
    Box(Modifier.fillMaxSize().background(scheme.background)) {
        Column(Modifier.fillMaxSize().padding(start = SearchDimens.Start)) {
            Text(
                tvString(R.string.tv_settings_sessions),
                color = scheme.onSurface,
                fontSize = SettingsDimens.TitleSize,
                fontWeight = FontWeight.SemiBold,
                modifier = Modifier.padding(start = SettingsDimens.TitleInset, top = SettingsDimens.TitleTop, bottom = SettingsDimens.ListTop),
            )
            val list = sessions
            when {
                failed -> {
                    Text(tvString(R.string.tv_settings_sessions_failed), color = scheme.error, fontSize = SettingsDimens.Body)
                    TvPill(tvString(R.string.tv_action_retry), { reload++ }, Modifier.focusRequester(first), TvPillKind.Button)
                }
                list == null -> TvLoadingCircle(scheme.onSurfaceVariant)
                else -> Row {
                    LazyColumn(Modifier.width(SettingsDimens.SessionsWidth), verticalArrangement = Arrangement.spacedBy(SettingsDimens.RowGap)) {
                        items(list, key = { it.id }) { session ->
                            val requester = remember(session.id) { rows.getOrPut(session.id) { FocusRequester() } }
                            SettingsRow(
                                sessionName(session),
                                onClick = { if (canManageSessions && !session.isCurrent) confirmation = confirmation.ask(session.id) },
                                modifier = Modifier.focusRequester(if (session == list.first()) first else requester),
                                value = if (session.isCurrent) session.deviceName else session.devicePlatform,
                                onFocused = { focused = session.id },
                            )
                        }
                    }
                    Spacer(Modifier.width(SettingsDimens.Gap))
                    val shown = list.firstOrNull { it.id == focused } ?: list.firstOrNull()
                    if (shown != null) {
                        val since = sessionDay(shown.createdAt, TvTexts.locale)?.let { tvString(R.string.tv_settings_sessions_since, it) }
                        val hint = when {
                            shown.isCurrent -> tvString(R.string.tv_settings_sessions_current_hint)
                            canManageSessions -> tvString(R.string.tv_settings_sessions_end_hint)
                            else -> null
                        }
                        SettingsHeading(sessionName(shown), listOfNotNull(since, hint).joinToString(" "), Modifier.padding(top = 9.dp).width(330.dp))
                    }
                }
            }
        }
        confirmation.pending?.let { id ->
            fun back() {
                scope.launch {
                    withFrameNanos { }
                    runCatching { (if (id == sessions?.firstOrNull()?.id) first else rows[id])?.requestFocus() }
                }
            }
            ConfirmBox(
                title = tvString(R.string.tv_sessions_end_confirm),
                confirmLabel = tvString(R.string.tv_sessions_end),
                onConfirm = {
                    val (next, target) = confirmation.confirm()
                    confirmation = next
                    if (target != null) end(target)
                },
                onCancel = {
                    confirmation = confirmation.cancel()
                    back()
                },
            )
        }
    }
}

@Composable
private fun sessionName(session: TvAccountSessionV1): String = when {
    session.isCurrent -> tvString(R.string.tv_settings_sessions_this_tv)
    else -> session.deviceName?.takeIf(String::isNotBlank) ?: session.devicePlatform?.takeIf(String::isNotBlank)
        ?: tvString(R.string.tv_settings_sessions_browser)
}
