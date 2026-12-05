package de.juloc.jularr.tv

import androidx.tv.material3.Icon
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.focus.onFocusChanged
import androidx.compose.ui.draw.clip
import androidx.compose.ui.Modifier
import androidx.compose.ui.Alignment
import androidx.compose.material.icons.outlined.Lock
import androidx.compose.material.icons.Icons
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.clickable
import androidx.compose.foundation.background
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.ui.unit.dp
import androidx.compose.foundation.lazy.items
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.tv.material3.Button
import androidx.tv.material3.MaterialTheme
import androidx.tv.material3.Text
import de.juloc.jularr.core.api.AppApiException
import de.juloc.jularr.core.api.profile.TvSelectableProfileV1
import de.juloc.jularr.core.api.profile.TvV1ProfileClient
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.launch

/**
 * Profile selection uses the original centered-TV panel and remote-friendly TV text input.
 * It does not invent a username or wrap a V1 token as a legacy account cookie.
 */
@Composable
internal fun TvV1ProfilesScreen(
    api: TvV1ProfileClient,
    onSwitched: () -> Unit,
    onBack: () -> Unit,
    onUnauthorized: () -> Unit,
) {
    val scope = rememberCoroutineScope()
    var profiles by remember(api) { mutableStateOf<List<TvSelectableProfileV1>>(emptyList()) }
    var loading by remember(api) { mutableStateOf(true) }
    var busy by remember(api) { mutableStateOf(false) }
    var selected by remember(api) { mutableStateOf<TvSelectableProfileV1?>(null) }
    var pin by remember(api) { mutableStateOf("") }
    var error by remember(api) { mutableStateOf<String?>(null) }
    var refresh by remember(api) { mutableStateOf(0) }

    LaunchedEffect(api, refresh) {
        loading = true
        try {
            profiles = api.profiles()
            error = null
        } catch (cancel: CancellationException) {
            throw cancel
        } catch (failure: Exception) {
            if (failure is AppApiException && failure.statusCode == 401) onUnauthorized()
            else error = failure.v1ProfilesError()
        } finally {
            loading = false
        }
    }

    fun choose(profile: TvSelectableProfileV1, suppliedPin: String?) {
        if (busy) return
        busy = true
        error = null
        scope.launch {
            try {
                api.selectProfile(profile.id, suppliedPin)
                pin = ""
                onSwitched() // Parent reloads capabilities and discards cached profile media.
            } catch (cancel: CancellationException) {
                throw cancel
            } catch (failure: Exception) {
                if (failure is AppApiException && failure.statusCode == 401) onUnauthorized()
                else error = failure.v1ProfilesError()
            } finally {
                busy = false
            }
        }
    }

    TvCenteredPanel(
        title = if (selected == null) "Profil wählen" else requireNotNull(selected).displayName,
        description = if (selected == null) "Wähle ein Jularr-Profil für diesen Fernseher."
            else "Dieses Profil ist mit einer PIN geschützt.",
    ) {
        if (error != null) Text(requireNotNull(error), color = MaterialTheme.colorScheme.error)
        if (loading || busy) {
            Text(if (loading) "Profile werden geladen …" else "Profil wird gewechselt …")
        } else if (selected != null) {
            val current = requireNotNull(selected)
            TvInput(
                value = pin,
                onValueChange = { value ->
                    pin = value.filter(Char::isDigit).take(current.pinLength ?: 20)
                    error = null
                },
                label = "Profil-PIN",
                placeholder = "PIN eingeben",
                password = true,
            )
            Button(
                enabled = !busy && pin.isNotBlank() &&
                    (current.pinLength == null || pin.length == current.pinLength),
                onClick = { choose(current, pin) },
            ) { Text(tvString(R.string.tv_profile_open)) }
            Button(onClick = {
                selected = null
                pin = ""
                error = null
            }) { Text(tvString(R.string.tv_profile_others)) }
        } else {
            // "Who is watching": large round avatars side by side; a lock marks a profile with a PIN.
            LazyRow(
                horizontalArrangement = Arrangement.spacedBy(28.dp),
                contentPadding = PaddingValues(vertical = 16.dp, horizontal = 8.dp),
            ) {
                items(profiles, key = { it.id }) { profile ->
                    TvProfileAvatar(profile.displayName, profile.isLocked) {
                        if (profile.isLocked) {
                            selected = profile
                            pin = ""
                        } else choose(profile, null)
                    }
                }
            }
            if (profiles.isEmpty()) Text(tvString(R.string.tv_profile_none))
        }
    }
}

private fun Exception.v1ProfilesError(): String =
    if (this is AppApiException) "Profil-API: $code (HTTP $statusCode)"
    else message ?: "Profile konnten nicht geladen werden."

@Composable
private fun TvProfileAvatar(name: String, locked: Boolean, onClick: () -> Unit) {
    var focused by remember { mutableStateOf(false) }
    val scale by animateFloatAsState(if (focused) 1.1f else 1f, label = "avatar")
    val scheme = MaterialTheme.colorScheme
    Column(horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.spacedBy(12.dp)) {
        Box(
            modifier = Modifier
                .size(112.dp)
                .graphicsLayer { scaleX = scale; scaleY = scale }
                .onFocusChanged { focused = it.isFocused }
                .clip(CircleShape)
                .background(if (focused) scheme.inverseSurface else scheme.surfaceVariant)
                .clickable(interactionSource = null, indication = null, onClick = onClick),
            contentAlignment = Alignment.Center,
        ) {
            Text(
                name.trim().take(1).uppercase(),
                style = MaterialTheme.typography.displaySmall,
                color = if (focused) scheme.inverseOnSurface else scheme.onSurface,
            )
        }
        Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(6.dp)) {
            if (locked) Icon(Icons.Outlined.Lock, contentDescription = "PIN", tint = scheme.onSurfaceVariant, modifier = Modifier.size(16.dp))
            Text(name, style = MaterialTheme.typography.titleMedium, color = if (focused) scheme.onSurface else scheme.onSurfaceVariant)
        }
    }
}
