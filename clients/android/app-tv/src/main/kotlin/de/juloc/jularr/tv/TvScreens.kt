package de.juloc.jularr.tv

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import androidx.tv.material3.Button
import androidx.tv.material3.MaterialTheme
import androidx.tv.material3.Text
import de.juloc.jularr.core.model.DiscoveredJularrServer

/** Choosing the server: the ones found on the network, or an address typed in. */
@Composable
fun TvSetupScreen(
    initialOrigin: String,
    error: String?,
    busy: Boolean,
    discovering: Boolean = false,
    discovered: List<DiscoveredJularrServer> = emptyList(),
    onConnect: (String) -> Unit,
    onDiscoverAgain: (() -> Unit)? = null,
) {
    var origin by rememberSaveable(initialOrigin) { mutableStateOf(initialOrigin) }
    var localError by remember { mutableStateOf<Throwable?>(null) }

    TvCenteredPanel(
        title = tvString(R.string.tv_setup_title),
        description = tvString(R.string.tv_setup_description),
    ) {
        if (discovering) {
            Text(
                text = tvString(R.string.tv_setup_discovering),
                style = MaterialTheme.typography.bodyMedium,
            )
        } else if (discovered.isNotEmpty()) {
            Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
                Text(
                    text = tvString(R.string.tv_setup_discovered_heading),
                    style = MaterialTheme.typography.titleMedium,
                )
                for (server in discovered) {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.spacedBy(12.dp),
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Column(modifier = Modifier.weight(1f)) {
                            Text(server.name, style = MaterialTheme.typography.bodyLarge)
                            Text(
                                text = server.origin,
                                style = MaterialTheme.typography.bodySmall,
                                color = MaterialTheme.colorScheme.onSurface.copy(alpha = 0.7f),
                            )
                        }
                        Button(enabled = !busy, onClick = { onConnect(server.origin) }) {
                            Text(tvString(R.string.tv_setup_discovered_connect))
                        }
                    }
                }
            }
            Text(
                text = tvString(R.string.tv_setup_manual_heading),
                style = MaterialTheme.typography.titleMedium,
            )
        }

        if (!discovering && onDiscoverAgain != null) {
            Button(enabled = !busy, onClick = onDiscoverAgain) {
                Text(tvString(R.string.tv_setup_discover_again))
            }
        }

        TvInput(
            value = origin,
            onValueChange = {
                origin = it
                localError = null
            },
            label = tvString(R.string.tv_setup_label_server),
            placeholder = tvString(R.string.tv_setup_placeholder_server),
        )

        val refused = localError?.let { failure -> if (failure is TvServerOrigin.Refused) tvString(failure.textRes) else failure.message }
        (refused ?: error)?.let {
            Text(
                text = it,
                color = MaterialTheme.colorScheme.error,
                style = MaterialTheme.typography.bodyMedium,
            )
        }

        Button(
            enabled = !busy,
            onClick = {
                val normalized = runCatching { TvServerOrigin.normalize(origin) }
                if (normalized.isFailure) {
                    localError = normalized.exceptionOrNull()
                } else {
                    localError = null
                    onConnect(normalized.getOrThrow())
                }
            },
        ) {
            Text(
                if (busy) {
                    tvString(R.string.tv_setup_button_connecting)
                } else {
                    tvString(R.string.tv_setup_button_continue)
                },
            )
        }
    }
}

