package de.juloc.jularr.tv.search

import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.remember
import androidx.lifecycle.ViewModelProvider
import androidx.lifecycle.ViewModelStore
import androidx.lifecycle.viewmodel.initializer
import androidx.lifecycle.viewmodel.viewModelFactory
import de.juloc.jularr.core.api.catalog.TvCatalogV1Client
import de.juloc.jularr.core.api.playbackextras.TvV1PlaybackExtrasClient
import de.juloc.jularr.core.model.InstanceCapabilities
import de.juloc.jularr.tv.TvLanguages
import de.juloc.jularr.tv.TvV1ClientFlow
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob

/** Search's view model lives as long as this server, account and set of rights are in use, like Home's. */
@Composable
internal fun rememberSearchViewModel(
    serverOrigin: String,
    account: String?,
    catalog: TvCatalogV1Client,
    flow: TvV1ClientFlow,
    capabilities: InstanceCapabilities,
    playbackExtras: TvV1PlaybackExtrasClient,
): SearchViewModel {
    val store = remember(serverOrigin, account, capabilities) { ViewModelStore() }
    DisposableEffect(store) { onDispose { store.clear() } }
    return remember(store) {
        val factory = viewModelFactory {
            initializer {
                SearchViewModel(
                    source = SearchRepository(
                        catalog, flow, capabilities,
                        languages = {
                            val preferences = playbackExtras.preferences()
                            TvLanguages.of(preferences.audioLanguage, preferences.subtitleLanguage, preferences.profileLanguage)
                        },
                    ),
                    scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate),
                )
            }
        }
        ViewModelProvider(store, factory)[SearchViewModel::class.java]
    }
}
