package de.juloc.jularr.tv

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxWidth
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
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import androidx.tv.material3.Button
import androidx.tv.material3.MaterialTheme
import androidx.tv.material3.Text
import de.juloc.jularr.core.api.AppApiException
import de.juloc.jularr.core.api.profile.TvAccountSessionV1
import de.juloc.jularr.core.api.profile.TvV1ProfileClient
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.launch
import java.util.UUID

/**
 * The V1 /sessions endpoint lists sessions of the current account. It is NOT the
 * former account chooser and it does not supply other account credentials.
 */
@Composable
internal fun TvV1SessionsScreen(
    api: TvV1ProfileClient,
    canManageSessions: Boolean,
    onUnauthorized: () -> Unit,
    onBack: () -> Unit,
) {
    var sessions by remember(api) { mutableStateOf<List<TvAccountSessionV1>>(emptyList()) }
    var loading by remember(api) { mutableStateOf(true) }
    var error by remember(api) { mutableStateOf<String?>(null) }
    var reload by remember(api) { mutableIntStateOf(0) }
    var confirming by remember(api) { mutableStateOf<UUID?>(null) }
    var changing by remember(api) { mutableStateOf(false) }
    val scope = rememberCoroutineScope()

    fun revoke(sessionId: UUID) {
        if (!canManageSessions || changing) return
        val target = sessions.firstOrNull { it.id == sessionId && !it.isCurrent } ?: return
        changing = true
        scope.launch {
            try {
                check(!api.revokeSession(target.id)) {
                    "Der Server meldete unerwartet, dass die aktuelle TV-Sitzung beendet wurde."
                }
                confirming = null
                reload++
            } catch (cancel: CancellationException) {
                throw cancel
            } catch (failure: AppApiException) {
                if (failure.statusCode == 401) onUnauthorized()
                else error = "Sitzung beenden: ${failure.code} (HTTP ${failure.statusCode})"
            } catch (failure: Exception) {
                error = failure.message ?: "Sitzung konnte nicht beendet werden."
            } finally {
                changing = false
            }
        }
    }


    LaunchedEffect(api, reload) {
        loading = true
        try {
            sessions = api.sessions()
            error = null
        } catch (cancel: CancellationException) {
            throw cancel
        } catch (failure: AppApiException) {
            if (failure.statusCode == 401) onUnauthorized()
            else error = "Sessions: ${failure.code} (HTTP ${failure.statusCode})"
        } catch (failure: Exception) {
            error = failure.message ?: "Die Sitzungen konnten nicht geladen werden."
        } finally {
            loading = false
        }
    }

    TvCenteredPanel(
        title = "Aktive Sitzungen",
        description = "Geräte und Browser dieses Jularr-Accounts. Dies ist keine Accountauswahl.",
    ) {
        if (loading) Text(tvString(R.string.tv_sessions_loading))
        if (error != null) {
            Text(requireNotNull(error), color = MaterialTheme.colorScheme.error)
            Button(onClick = { reload++ }) { Text(tvString(R.string.tv_action_retry)) }
        }
        if (!loading && error == null) {
            if (sessions.isEmpty()) Text(tvString(R.string.tv_sessions_empty))
            LazyColumn(verticalArrangement = Arrangement.spacedBy(10.dp)) {
                items(sessions, key = { it.id }) { session ->
                    Column(
                        modifier = Modifier.fillMaxWidth(),
                        verticalArrangement = Arrangement.spacedBy(3.dp),
                    ) {
                        Text(
                            session.deviceName?.takeIf(String::isNotBlank)
                                ?: session.devicePlatform?.takeIf(String::isNotBlank)
                                ?: "Browser-Sitzung",
                            style = MaterialTheme.typography.titleMedium,
                        )
                        Text(
                            listOfNotNull(
                                session.devicePlatform,
                                if (session.isCurrent) "Dieses Gerät" else null,
                                "Qualitätsprofil ${session.playbackQuality}",
                            ).joinToString(" · "),
                            style = MaterialTheme.typography.bodySmall,
                        )
                        if (canManageSessions && !session.isCurrent) {
                            if (confirming == session.id) {
                                Text(tvString(R.string.tv_sessions_end_confirm))
                                Button(
                                    enabled = !changing,
                                    onClick = { revoke(session.id) },
                                ) { Text(tvString(R.string.tv_sessions_end_yes)) }
                                Button(
                                    enabled = !changing,
                                    onClick = { confirming = null },
                                ) { Text(tvString(R.string.tv_action_cancel)) }
                            } else {
                                Button(
                                    enabled = !changing,
                                    onClick = { confirming = session.id },
                                ) { Text(tvString(R.string.tv_sessions_end)) }
                            }
                        }
                    }
                }
            }
            Button(onClick = { reload++ }) { Text(tvString(R.string.tv_action_refresh)) }
        }
        Button(onClick = onBack) { Text(tvString(R.string.tv_settings_back)) }
    }
}
