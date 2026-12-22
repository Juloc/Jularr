package de.juloc.jularr.tv.home

import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.remember
import androidx.compose.ui.platform.LocalContext
import androidx.lifecycle.ViewModelProvider
import androidx.lifecycle.ViewModelStore
import androidx.lifecycle.viewmodel.initializer
import androidx.lifecycle.viewmodel.viewModelFactory
import de.juloc.jularr.core.api.catalog.TvCatalogV1Client
import de.juloc.jularr.core.model.InstanceCapabilities
import de.juloc.jularr.core.api.playbackextras.TvV1PlaybackExtrasClient
import de.juloc.jularr.tv.TvJsonFiles
import de.juloc.jularr.tv.TvLanguages
import de.juloc.jularr.tv.TvV1ClientFlow
import de.juloc.jularr.tv.request.TvRequestsStore
import de.juloc.jularr.tv.tvAccountKey
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import java.io.File

/** Home's view model lives as long as this server, account and set of rights are in use, and is dropped with them. */
@Composable
internal fun rememberHomeViewModel(
    serverOrigin: String,
    account: String?,
    catalog: TvCatalogV1Client,
    flow: TvV1ClientFlow,
    capabilities: InstanceCapabilities,
    playbackExtras: TvV1PlaybackExtrasClient,
    preloaded: HomeSnapshotPreload?,
    requests: TvRequestsStore,
): HomeViewModel {
    val cacheDir = LocalContext.current.applicationContext.cacheDir
    val store = remember(serverOrigin, account, capabilities) { ViewModelStore() }
    DisposableEffect(store) { onDispose { store.clear() } }
    return remember(store) {
        val factory = viewModelFactory {
            initializer {
                HomeViewModel(
                    repository = HomeRepository(
                        catalog, flow, capabilities,
                        languages = {
                            val preferences = playbackExtras.preferences()
                            TvLanguages.of(preferences.audioLanguage, preferences.subtitleLanguage, preferences.profileLanguage)
                        },
                    ),
                    snapshots = HomeSnapshotStore(TvJsonFiles(File(cacheDir, HOME_SNAPSHOT_FOLDER))),
                    accountKey = tvAccountKey(serverOrigin, account),
                    io = Dispatchers.IO,
                    scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate),
                    preloaded = preloaded,
                    requests = requests,
                )
            }
        }
        ViewModelProvider(store, factory)[HomeViewModel::class.java]
    }
}

internal const val HOME_SNAPSHOT_FOLDER = "home"
