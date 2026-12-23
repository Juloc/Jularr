package de.juloc.jularr.phone.session

import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import de.juloc.jularr.core.api.DeviceTokenStore
import de.juloc.jularr.core.api.catalog.HttpTvCatalogV1Client
import de.juloc.jularr.core.api.catalog.TvCatalogV1Client
import de.juloc.jularr.core.api.playback.HttpTvPlaybackV1Client
import de.juloc.jularr.core.api.playback.TvPlaybackV1Client
import de.juloc.jularr.core.api.playbackextras.HttpTvV1PlaybackExtrasClient
import de.juloc.jularr.core.api.playbackextras.TvV1PlaybackExtrasClient
import de.juloc.jularr.core.api.profile.HttpTvV1ProfileClient
import de.juloc.jularr.core.api.profile.TvV1ProfileClient
import de.juloc.jularr.core.api.remote.HttpRemoteV1Client
import de.juloc.jularr.core.api.tvlegacy.HttpTvV1LegacyFeaturesClient
import de.juloc.jularr.core.app.details.DetailsRepository
import de.juloc.jularr.core.app.home.HomeData
import de.juloc.jularr.core.app.home.HomeSnapshotStore
import de.juloc.jularr.core.app.media.CoverFacts
import de.juloc.jularr.core.app.media.Languages
import de.juloc.jularr.core.app.media.Rights
import de.juloc.jularr.core.app.media.Watchlist
import de.juloc.jularr.core.app.request.RequestKind
import de.juloc.jularr.core.app.request.RequestsStore
import de.juloc.jularr.core.app.search.RecentSearches
import de.juloc.jularr.core.app.search.SearchRepository
import de.juloc.jularr.core.model.InstanceCapabilities
import de.juloc.jularr.phone.remote.RemoteHolder
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.launch

/**
 * What is alive for the current account: its clients, which share one token store, what the server said about it, and the
 * pages' state. A switch of the account builds a new one.
 */
internal class CurrentAccount(
    val origin: String,
    val accountKey: String,
    val tokens: DeviceTokenStore,
    homeSnapshots: HomeSnapshotStore,
    homeKey: String,
    recentSearches: RecentSearches,
    /** The Home last seen, already read, so it stands on the first picture. */
    knownHome: HomeData? = null,
) {
    val catalog: TvCatalogV1Client = HttpTvCatalogV1Client(origin, tokens)
    val playback: TvPlaybackV1Client = HttpTvPlaybackV1Client(origin, tokens)
    val playbackExtras: TvV1PlaybackExtrasClient = HttpTvV1PlaybackExtrasClient(origin, tokens)
    val profile: TvV1ProfileClient = HttpTvV1ProfileClient(origin, tokens)

    /** Null until the server, or the last start, told what this account may do. */
    var capabilities by mutableStateOf<InstanceCapabilities?>(null)

    /** The server did not answer and nothing is known from before. */
    var unreachable by mutableStateOf(false)

    /** Empty until the server told the account's name. */
    var name by mutableStateOf("")

    /** The place among the accounts of this phone, for the colour of its circle. */
    var colorIndex by mutableStateOf(0)

    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    val rights: Rights get() = Rights(capabilities)

    private val languages: suspend () -> Languages = {
        val preferences = playbackExtras.preferences()
        Languages.of(preferences.audioLanguage, preferences.subtitleLanguage, preferences.profileLanguage)
    }
    private val requests = RequestsStore(catalog, { rights })
    private val detailsRepository = DetailsRepository(catalog, { rights }, languages)
    private val watchlist = Watchlist(catalog)
    val titles = TitleActions(watchlist, detailsRepository, requests, scope)

    /** What the covers on screen say; a request that moves on is asked about again. */
    val covers = CoverFacts(catalog, watchlist, scope)

    init {
        scope.launch {
            var before = emptyMap<Long, RequestKind>()
            requests.state.map { state -> state.byWork.mapValues { it.value.kind } }.distinctUntilChanged().collect { now ->
                covers.refresh((now.keys + before.keys).filter { now[it] != before[it] })
                before = now
            }
        }
    }

    /** The account's TVs and the steering of one of them. */
    val remote = RemoteHolder(
        HttpRemoteV1Client(origin, tokens), catalog, playbackExtras, detailsRepository,
        SearchRepository(catalog, { rights }, languages),
    )

    val pages = Pages(
        catalog, { rights }, languages, requests, detailsRepository, titles, homeSnapshots, homeKey,
        playbackExtras, profile, HttpTvV1LegacyFeaturesClient(origin, tokens), recentSearches, knownHome,
    )

    fun close() {
        remote.shutdown()
        pages.close()
        scope.cancel()
    }
}
