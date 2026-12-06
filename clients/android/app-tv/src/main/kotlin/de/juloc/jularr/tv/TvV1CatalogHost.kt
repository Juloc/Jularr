package de.juloc.jularr.tv

import kotlinx.coroutines.withContext
import kotlinx.coroutines.Dispatchers
import de.juloc.jularr.core.update.UpdatePreferences
import de.juloc.jularr.core.update.UpdateManager
import de.juloc.jularr.core.update.UpdateCheckResult
import de.juloc.jularr.core.update.AppVariant
import de.juloc.jularr.core.api.catalog.TvHomeRowV1
import androidx.activity.compose.BackHandler
import androidx.compose.foundation.focusGroup
import androidx.compose.foundation.layout.Box
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.focus.onFocusChanged
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import androidx.tv.material3.Surface
import androidx.tv.material3.SurfaceDefaults
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.ui.platform.LocalContext
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.tv.material3.Button
import androidx.tv.material3.MaterialTheme
import androidx.tv.material3.Text
import de.juloc.jularr.core.api.AppApiException
import de.juloc.jularr.core.api.catalog.HttpTvCatalogV1Client
import de.juloc.jularr.core.api.playback.HttpTvCompanionV1Client
import de.juloc.jularr.core.api.playback.TvCompanionV1Client
import de.juloc.jularr.core.api.catalog.TvContinueItemV1
import de.juloc.jularr.core.api.catalog.TvCollectionV1
import de.juloc.jularr.core.api.catalog.TvCatalogV1Client
import de.juloc.jularr.core.api.catalog.TvWorkAvailabilityV1
import de.juloc.jularr.core.api.catalog.TvPersonV1
import de.juloc.jularr.core.api.catalog.TvWorkCardV1
import de.juloc.jularr.core.api.catalog.TvWorkCreditV1
import de.juloc.jularr.core.api.catalog.TvWorkEpisodeV1
import de.juloc.jularr.core.api.tvlegacy.HttpTvV1LegacyFeaturesClient
import de.juloc.jularr.core.api.playbackextras.HttpTvV1PlaybackExtrasClient
import de.juloc.jularr.core.api.profile.HttpTvV1ProfileClient
import de.juloc.jularr.core.api.profile.TvV1ProfileClient
import de.juloc.jularr.core.model.AnimeDetail
import de.juloc.jularr.core.model.ClientLibrary
import de.juloc.jularr.core.model.InstanceCapabilities
import de.juloc.jularr.core.model.WatchlistItem
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.delay
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch

/**
 * Transitional data host for the *original* TV Compose screens, not a replacement TV design.
 * /api/v1 never goes through the old cookie-based TvAppController or TvClientFlow.
 * Media3 playback is owned by TvV1PlaybackHost; this host only navigates between surfaces.
 */
@Composable
fun TvV1CatalogHost(
    serverOrigin: String,
    capabilities: InstanceCapabilities,
    deviceSession: TvV1DeviceSession,
    onAuthenticationExpired: () -> Unit,
    onProfileChanged: () -> Unit,
    onSignedOut: () -> Unit,
    onChangeServer: () -> Unit,
    onSwitchAccount: () -> Unit,
) {
    val catalog: TvCatalogV1Client = remember(serverOrigin, deviceSession) {
        HttpTvCatalogV1Client(serverOrigin, deviceSession.authenticatedTokenStore())
    }
    val flow = remember(serverOrigin, catalog, capabilities) {
        TvV1ClientFlow(catalog, capabilities)
    }
    val profileApi: TvV1ProfileClient = remember(serverOrigin, deviceSession) {
        HttpTvV1ProfileClient(serverOrigin, deviceSession.authenticatedTokenStore())
    }
    var updateHint by remember(serverOrigin) { mutableStateOf<TvUpdateHint?>(null) }
    val textContext = LocalContext.current.applicationContext
    // At start: does the server need a newer app, and (at most once a day, when checks are on) has GitHub a newer one?
    LaunchedEffect(catalog) {
        val minimum = try {
            catalog.tvMinimumVersion()
        } catch (cancel: CancellationException) {
            throw cancel
        } catch (_: Exception) {
            null
        }
        val preferences = UpdatePreferences(textContext)
        val store = TvUpdateHintStore(textContext)
        if (preferences.checksEnabled && UpdatePreferences.isCheckDue(preferences.lastCheckedAtMillis)) {
            preferences.lastCheckedAtMillis = System.currentTimeMillis()
            val result = try {
                withContext(Dispatchers.IO) { UpdateManager().checkForUpdate(BuildConfig.VERSION_NAME, AppVariant.Tv) }
            } catch (cancel: CancellationException) {
                throw cancel
            } catch (_: Exception) {
                null
            }
            when (result) {
                is UpdateCheckResult.UpdateAvailable -> store.lastAvailableVersion = result.version
                UpdateCheckResult.UpToDate -> store.lastAvailableVersion = null
                else -> Unit
            }
        }
        val available = store.lastAvailableVersion?.takeIf { preferences.checksEnabled && preferences.shouldPrompt(it) }
        updateHint = TvUpdateHints.choose(BuildConfig.VERSION_NAME, minimum, available)
    }
    // The texts in this profile's language. On an old server or offline the last ones (or the app's own English) stay.
    LaunchedEffect(profileApi, capabilities) {
        runCatching { profileApi.texts("tv.") }.onSuccess { if (it.isNotEmpty()) TvTexts.replace(textContext, it) }
    }
    // The side menu as this server and profile have it. Offline the last one stays.
    LaunchedEffect(catalog, capabilities) {
        try {
            TvMenu.replace(textContext, catalog.tvMenu())
        } catch (cancel: CancellationException) {
            throw cancel
        } catch (_: Exception) {
        }
    }
    // The profile's accent, as chosen on the web. Offline the last one stays.
    LaunchedEffect(catalog, capabilities) {
        try {
            TvLook.replace(textContext, catalog.tvAccent())
        } catch (cancel: CancellationException) {
            throw cancel
        } catch (_: Exception) {
        }
    }
    val scope = rememberCoroutineScope()
    val playbackExtras = remember(serverOrigin, deviceSession) {
        HttpTvV1PlaybackExtrasClient(serverOrigin, deviceSession.authenticatedTokenStore())
    }
    val legacy = remember(serverOrigin, deviceSession) {
        HttpTvV1LegacyFeaturesClient(serverOrigin, deviceSession.authenticatedTokenStore())
    }
    val launches: TvCompanionV1Client = remember(serverOrigin, deviceSession) {
        HttpTvCompanionV1Client(serverOrigin, deviceSession.authenticatedTokenStore())
    }
    // The phone request ("Play on TV") behind the current playback, if a phone started it.
    var launchId by remember(serverOrigin) { mutableStateOf<String?>(null) }
    val focusMemory = remember(serverOrigin) { TvFocusMemory() }
    var navigation by remember(serverOrigin) { mutableStateOf(TvV1NavigationState()) }
    val page = navigation.page
    fun openPage(
        next: TvV1CatalogPage,
        workId: Long? = null,
        personId: Long? = null,
        workUnitId: Long? = null,
    ) {
        navigation = TvV1AppController.open(navigation, next, workId, personId, workUnitId)
    }
    var searchQuery by remember(serverOrigin) { mutableStateOf("") }
    var category by remember(serverOrigin) { mutableStateOf(TvContentFilter.ALL) }
    var reload by remember(serverOrigin) { mutableIntStateOf(0) }
    var loading by remember(serverOrigin) { mutableStateOf(false) }
    var settingsSignOutRequested by remember(serverOrigin) { mutableStateOf(false) }
    var error by remember(serverOrigin) { mutableStateOf<String?>(null) }
    var library by remember(serverOrigin) { mutableStateOf(ClientLibrary(emptyList())) }
    var homeNextPage by remember(serverOrigin) { mutableStateOf<Int?>(null) }
    var searchNextPage by remember(serverOrigin) { mutableStateOf<Int?>(null) }
    var watchlistNextPage by remember(serverOrigin) { mutableStateOf<Int?>(null) }
    var watchlistSort by remember(serverOrigin) { mutableStateOf(TvWatchlistSort.NEWEST) }
    var fetchingNextPage by remember(serverOrigin) { mutableStateOf(false) }
    var pagingError by remember(serverOrigin) { mutableStateOf<String?>(null) }
    var searchResults by remember(serverOrigin) { mutableStateOf(ClientLibrary(emptyList())) }
    var continueWatching by remember(serverOrigin) { mutableStateOf<List<TvContinueItemV1>>(emptyList()) }
    var showContinueWatching by remember(serverOrigin) { mutableStateOf(true) }
    var homeShelfOrder by remember(serverOrigin) { mutableStateOf(listOf(1, 4, 5)) }
    var homeRows by remember(serverOrigin) { mutableStateOf<List<TvHomeRowV1>?>(null) }
    var checkUpdateOnOpen by remember(serverOrigin) { mutableStateOf(false) }
    // Only the visit opened from the hint checks at once; Settings opened normally keeps its once-a-day rule.
    LaunchedEffect(page) { if (page != TvV1CatalogPage.Settings) checkUpdateOnOpen = false }
    var discoverHomeFeeds by remember(serverOrigin) { mutableStateOf<List<TvV1HomeVideoFeed>>(emptyList()) }
    var detailSeasonNumber by remember(serverOrigin) { mutableStateOf<Int?>(null) }
    var detailRequestable by remember(serverOrigin) { mutableStateOf(false) }
    var watchlist by remember(serverOrigin) { mutableStateOf<List<WatchlistItem>>(emptyList()) }
    var collections by remember(serverOrigin) { mutableStateOf<List<TvCollectionV1>>(emptyList()) }
    var selectedCollectionId by remember(serverOrigin) { mutableStateOf<Long?>(null) }
    var collectionsError by remember(serverOrigin) { mutableStateOf<String?>(null) }
    var details by remember(serverOrigin) { mutableStateOf<AnimeDetail?>(null) }
    var isWatchlisted by remember(serverOrigin) { mutableStateOf(false) }
    var watchlistBusy by remember(serverOrigin) { mutableStateOf(false) }
    var watchlistError by remember(serverOrigin) { mutableStateOf<String?>(null) }
    var detailedTitle by remember(serverOrigin) { mutableStateOf("") }
    var credits by remember(serverOrigin) { mutableStateOf<List<TvWorkCreditV1>>(emptyList()) }
    var selectedPersonId by remember(serverOrigin) { mutableStateOf<Long?>(null) }
    var selectedPerson by remember(serverOrigin) { mutableStateOf<TvPersonV1?>(null) }
    var personWorks by remember(serverOrigin) { mutableStateOf<List<TvWorkCardV1>>(emptyList()) }
    var personWorksNextPage by remember(serverOrigin) { mutableStateOf<Int?>(null) }
    var personWorksPagingBusy by remember(serverOrigin) { mutableStateOf(false) }
    var personWorksPagingError by remember(serverOrigin) { mutableStateOf<String?>(null) }
    var fractionalEpisodes by remember(serverOrigin) {
        mutableStateOf<List<de.juloc.jularr.core.api.catalog.TvWorkEpisodeV1>>(emptyList())
    }
    var detailWorkId by remember(serverOrigin) { mutableStateOf<Long?>(null) }
    var selectedWorkUnitId by remember(serverOrigin) { mutableStateOf<Long?>(null) }
    var episodeByUnit by remember(serverOrigin) { mutableStateOf<Map<Long, TvWorkEpisodeV1>>(emptyMap()) }
    var detailAssetByUnit by remember(serverOrigin) { mutableStateOf<Map<String, Long?>>(emptyMap()) }
    var playableMovieAssets by remember(serverOrigin) { mutableStateOf<List<TvWorkAvailabilityV1>>(emptyList()) }
    var movieAssetNextPage by remember(serverOrigin) { mutableStateOf<Int?>(null) }
    var movieAssetPagingBusy by remember(serverOrigin) { mutableStateOf(false) }
    var movieAssetPagingError by remember(serverOrigin) { mutableStateOf<String?>(null) }
    var selectedEpisodeId by remember(serverOrigin) { mutableStateOf<String?>(null) }
    var selectedAssetId by remember(serverOrigin) { mutableStateOf<Long?>(null) }

    fun playAsset(mediaAssetId: Long?, episodeId: String? = null) {
        launchId = null
        selectedEpisodeId = episodeId
        selectedWorkUnitId = episodeId?.toLongOrNull()
        selectedAssetId = mediaAssetId
        if (mediaAssetId == null) {
            openPage(TvV1CatalogPage.PlaybackPending)
            return
        }
        if (!capabilities.hasModule("Playback") || !capabilities.hasPermission("profile.playback")) {
            error = "Dieses Profil hat keine Wiedergabeberechtigung."
            return
        }
        navigation = TvV1AppController.playback(
            navigation, mediaAssetId, detailWorkId, selectedWorkUnitId,
        )
    }

    fun openWork(rawId: String, seasonNumber: Int? = null) {
        val workId = rawId.toLongOrNull()
        if (workId == null || workId <= 0) {
            error = "Ungültige Work-ID der Jularr-Instanz."
            return
        }
        detailWorkId = workId
        detailSeasonNumber = seasonNumber
        detailRequestable = false
        details = null
        episodeByUnit = emptyMap()
        playableMovieAssets = emptyList()
        movieAssetNextPage = null
        movieAssetPagingError = null
        selectedWorkUnitId = null
        selectedEpisodeId = null
        error = null
        navigation = TvV1AppController.work(navigation, workId)
    }

    fun openEpisode(rawId: String) {
        val unitId = rawId.toLongOrNull()
        if (unitId == null || !episodeByUnit.containsKey(unitId)) {
            error = "Diese Folge existiert nicht im aktuellen Work."
            return
        }
        val workId = requireNotNull(detailWorkId)
        navigation = TvV1AppController.episode(
            navigation, workId, unitId, episodeByUnit.keys,
        )
        selectedWorkUnitId = unitId
    }

    fun loadNextPage(which: TvV1CatalogPage) {
        if (fetchingNextPage || page != which) return
        val next = when (which) {
            TvV1CatalogPage.Home -> homeNextPage
            TvV1CatalogPage.Search -> searchNextPage
            TvV1CatalogPage.Watchlist -> watchlistNextPage
            else -> null
        } ?: return
        val requestedQuery = searchQuery
        val requestedCollection = selectedCollectionId
        val requestedSort = watchlistSort
        fetchingNextPage = true
        pagingError = null
        scope.launch {
            try {
                if (which == TvV1CatalogPage.Watchlist) {
                    val result = if (requestedCollection != null) {
                        flow.collectionPage(requestedCollection, next)
                    } else flow.watchlistPage(next, if (requestedSort == TvWatchlistSort.TITLE_ASC) 2 else 1)
                    if (page == which && selectedCollectionId == requestedCollection && watchlistSort == requestedSort) {
                        val cards = TvV1LegacyUiModels.watchlist(result.items)
                        watchlist = (watchlist + cards).distinctBy { it.id }
                        watchlistNextPage = if (result.hasMore) next + 1 else null
                    }
                } else {
                    val result = flow.videoPage(next, if (which == TvV1CatalogPage.Search) requestedQuery else null)
                    if (page == which && (which != TvV1CatalogPage.Search || searchQuery == requestedQuery)) {
                        val added = TvV1LegacyUiModels.videoLibrary(result.items).anime
                        if (which == TvV1CatalogPage.Home) {
                            library = ClientLibrary((library.anime + added).distinctBy { it.id })
                            homeNextPage = if (result.hasMore) next + 1 else null
                        } else {
                            searchResults = ClientLibrary((searchResults.anime + added).distinctBy { it.id })
                            searchNextPage = if (result.hasMore) next + 1 else null
                        }
                    }
                }
            } catch (failure: AppApiException) {
                if (failure.statusCode == 401) onAuthenticationExpired()
                else pagingError = "Weitere Medien: ${failure.code} (HTTP ${failure.statusCode})"
            } catch (failure: Exception) {
                pagingError = failure.message ?: "Weitere Medien konnten nicht geladen werden."
            } finally {
                fetchingNextPage = false
            }
        }
    }

    fun loadMorePersonWorks() {
        val requestedPerson = selectedPersonId ?: return
        val requestedPage = personWorksNextPage ?: return
        if (personWorksPagingBusy || page != TvV1CatalogPage.Person) return
        personWorksPagingBusy = true
        personWorksPagingError = null
        scope.launch {
            try {
                val result = catalog.personWorks(requestedPerson, requestedPage, pageSize = 100)
                check(result.page == requestedPage && result.pageSize == 100)
                if (page == TvV1CatalogPage.Person && selectedPersonId == requestedPerson) {
                    personWorks = (personWorks + result.items.filter {
                        TvV1LegacyUiModels.isVideo(it.mediaTypeId)
                    }).distinctBy { it.id }
                    personWorksNextPage = if (result.items.size == 100) requestedPage + 1 else null
                }
            } catch (failure: AppApiException) {
                if (failure.statusCode == 401) onAuthenticationExpired()
                else personWorksPagingError = "Filmografie: ${failure.code} (HTTP ${failure.statusCode})"
            } catch (failure: Exception) {
                personWorksPagingError = failure.message ?: "Weitere Werke konnten nicht geladen werden."
            } finally { personWorksPagingBusy = false }
        }
    }

    fun loadMoreMovieAssets() {
        val targetWorkId = detailWorkId ?: return
        val next = movieAssetNextPage ?: return
        if (movieAssetPagingBusy || page != TvV1CatalogPage.MovieEditions) return
        movieAssetPagingBusy = true
        movieAssetPagingError = null
        scope.launch {
            try {
                val result = flow.movieAssetsPage(targetWorkId, next)
                if (page == TvV1CatalogPage.MovieEditions && detailWorkId == targetWorkId) {
                    playableMovieAssets = (playableMovieAssets + result.items).distinctBy { it.id }
                    movieAssetNextPage = if (result.hasMore) next + 1 else null
                }
            } catch (failure: AppApiException) {
                if (failure.statusCode == 401) onAuthenticationExpired()
                else movieAssetPagingError = "Filmversionen: ${failure.code} (HTTP ${failure.statusCode})"
            } catch (failure: Exception) {
                movieAssetPagingError = failure.message ?: "Weitere Filmversionen konnten nicht geladen werden."
            } finally {
                movieAssetPagingBusy = false
            }
        }
    }

    fun back() {
        error = null
        val restored = TvV1AppController.back(navigation)
        navigation = restored
        val restoredWorkId = restored.current.workId
        if (restoredWorkId != null && restoredWorkId != detailWorkId) {
            detailWorkId = restoredWorkId
            details = null // Reload selected Work's real metadata, not the last opened Work.
            episodeByUnit = emptyMap()
        }
        restored.current.personId?.let { selectedPersonId = it }
        restored.current.workUnitId?.let { selectedWorkUnitId = it }
    }

    androidx.compose.runtime.LaunchedEffect(settingsSignOutRequested) {
        if (settingsSignOutRequested) {
            try {
                profileApi.signOut()
                onSignedOut()
            } catch (failure: Exception) {
                if (failure is AppApiException && failure.statusCode == 401) onAuthenticationExpired()
                else error = failure.message ?: "Die Session konnte nicht abgemeldet werden."
            } finally {
                settingsSignOutRequested = false
            }
        }
    }

    // "Play on TV": while the app is open it asks every few seconds whether a phone of this account and profile
    // wants something played; asking is also what lists this TV in the phone's cast menu.
    LaunchedEffect(launches, capabilities) {
        if (!capabilities.hasModule("Playback") || !capabilities.hasPermission("profile.playback")) return@LaunchedEffect
        while (isActive) {
            try {
                launches.nextLaunch()?.let { launch ->
                    detailedTitle = "" // The player names the title from the asset itself.
                    detailWorkId = null
                    playAsset(launch.mediaAssetId)
                    launchId = launch.id
                }
            } catch (cancel: CancellationException) {
                throw cancel
            } catch (failure: AppApiException) {
                if (failure.statusCode == 401) {
                    onAuthenticationExpired()
                    return@LaunchedEffect
                }
            } catch (_: Exception) {
                // A missed ask only delays the next one.
            }
            delay(4_000L)
        }
    }

    // TvPlayerScreen handles Back itself so it can end its /api/v1 session first.
    BackHandler(enabled = page != TvV1CatalogPage.Home && page != TvV1CatalogPage.Player) { back() }

    LaunchedEffect(serverOrigin, page, searchQuery, detailWorkId, selectedPersonId,
        selectedCollectionId, watchlistSort, reload) {
        error = null
        loading = true
        try {
            when (page) {
                TvV1CatalogPage.Home -> {
                    val home = flow.home()
                    library = home.library
                    continueWatching = home.continueWatching
                    showContinueWatching = home.showContinueWatching
                    homeShelfOrder = home.shelfOrder
                    homeRows = home.rows
                    homeNextPage = if (home.hasMoreVideo) 2 else null
                    pagingError = null
                }
                TvV1CatalogPage.Search -> {
                    if (searchQuery.isNotBlank()) delay(300)
                    searchResults = flow.search(searchQuery)
                    searchNextPage = if (searchResults.anime.size == 100) 2 else null
                    pagingError = null
                }
                TvV1CatalogPage.Watchlist -> {
                    // Collections and the ordinary Watchlist are separate, real
                    // API data sources. Never reuse stale works when selecting one.
                    watchlist = emptyList()
                    val first = if (selectedCollectionId != null) {
                        flow.collectionPage(requireNotNull(selectedCollectionId), 1)
                    } else flow.watchlistPage(1, if (watchlistSort == TvWatchlistSort.TITLE_ASC) 2 else 1)
                    watchlist = TvV1LegacyUiModels.watchlist(first.items)
                    watchlistNextPage = if (first.hasMore) 2 else null
                    pagingError = null
                }
                TvV1CatalogPage.Details -> {
                    val workId = requireNotNull(detailWorkId)
                    // Like the web Details page: a title without details takes them from its catalog first.
                    check(!catalog.openWork(workId)) { "Die Details dieses Titels sind derzeit nicht verfügbar." }
                    val result = flow.work(workId)
                    isWatchlisted = result.isWatchlisted
                    detailRequestable = result.isRequestable
                    watchlistError = null
                    detailedTitle = result.title
                    playableMovieAssets = result.availableMovieAssets
                    movieAssetNextPage = if (result.hasMoreMovieAssets) 2 else null
                    movieAssetPagingError = null
                    fractionalEpisodes = result.fractionalEpisodes
                    episodeByUnit = result.episodeByUnit
                    detailAssetByUnit = result.assetByUnit
                    details = result.detail
                }
                TvV1CatalogPage.Episode -> Unit
                TvV1CatalogPage.Credits -> {
                    val workId = requireNotNull(detailWorkId)
                    credits = catalog.credits(workId)
                }
                TvV1CatalogPage.Person -> {
                    val personId = requireNotNull(selectedPersonId)
                    selectedPerson = catalog.person(personId)
                    val first = catalog.personWorks(personId, page = 1, pageSize = 100)
                    check(first.page == 1 && first.pageSize == 100)
                    personWorks = first.items.filter { TvV1LegacyUiModels.isVideo(it.mediaTypeId) }
                    personWorksNextPage = if (first.items.size == 100) 2 else null
                    personWorksPagingError = null
                }
                TvV1CatalogPage.PlaybackPending, TvV1CatalogPage.Player,
                TvV1CatalogPage.MovieEditions, TvV1CatalogPage.Settings,
                TvV1CatalogPage.ProfileSelect, TvV1CatalogPage.Discover,
                TvV1CatalogPage.Statistics, TvV1CatalogPage.Sessions -> Unit
            }
        } catch (cancel: CancellationException) {
            throw cancel
        } catch (failure: AppApiException) {
            if (failure.statusCode == 401) {
                onAuthenticationExpired()
                return@LaunchedEffect
            }
            error = "Jularr-API: ${failure.code} (HTTP ${failure.statusCode})"
        } catch (failure: Exception) {
            error = failure.message ?: "Die Medien konnten nicht geladen werden."
        } finally {
            loading = false
        }
    }

    // Collections are optional to the user's Favorites. Failure to list them
    // must not blank the main Watchlist or open a session with missing rights.
    LaunchedEffect(serverOrigin, page, flow, reload) {
        if (page != TvV1CatalogPage.Watchlist || !flow.canReadCollections()) {
            collections = emptyList()
            collectionsError = null
            if (!flow.canReadCollections()) selectedCollectionId = null
            return@LaunchedEffect
        }
        try {
            val loaded = flow.collections()
            collections = loaded
            collectionsError = null
            if (selectedCollectionId != null && loaded.none { it.id == selectedCollectionId }) {
                selectedCollectionId = null
            }
        } catch (cancel: CancellationException) {
            throw cancel
        } catch (failure: AppApiException) {
            if (failure.statusCode == 401) onAuthenticationExpired()
            else collectionsError = "Sammlungen: ${failure.code} (HTTP ${failure.statusCode})"
        } catch (failure: Exception) {
            collectionsError = failure.message ?: "Sammlungen konnten nicht geladen werden."
        }
    }

    // Remote rankings are optional: the library/Continue sections are independent.
    // Refresh only while Home is mounted; scoped concurrency and timeout are
    // implemented in the typed V1 flow, not in the Compose presentation layer.
    LaunchedEffect(catalog, capabilities, page, homeShelfOrder, homeRows, reload) {
        if (page != TvV1CatalogPage.Home || 5 !in homeShelfOrder ||
            !capabilities.hasModule("Library") ||
            !capabilities.hasPermission("profile.media.read")
        ) {
            discoverHomeFeeds = emptyList()
            return@LaunchedEffect
        }
        discoverHomeFeeds = emptyList()
        try {
            val wanted = homeRows?.mapNotNull { row ->
                val scope = row.scopeSlug
                val feed = row.discoverFeedTypeId
                if (row.kind == "discover" && scope != null && feed != null) scope to feed else null
            }
            TvV1HomeDiscoverFlow(catalog).load(wanted) { discoverHomeFeeds = it }
        } catch (cancel: CancellationException) {
            throw cancel
        } catch (failure: AppApiException) {
            if (failure.statusCode == 401) onAuthenticationExpired()
            // A provider error must not replace local library content.
        } catch (_: Exception) {
            // Optional provider content is unavailable; the local Home remains.
        }
    }

    val authorization = deviceSession.authenticatedTokenStore().current
        ?.let { mapOf("Authorization" to "Bearer $it") }.orEmpty()

    when (page) {
        TvV1CatalogPage.Home, TvV1CatalogPage.Watchlist -> {
            Row(modifier = androidx.compose.ui.Modifier.fillMaxSize()) {
                TvSidebar(
                    selected = if (page == TvV1CatalogPage.Home) TvRoute.Home else TvRoute.Watchlist,
                    focusMemory = focusMemory,
                    onSelect = { route ->
                        when (route) {
                            TvRoute.Home -> openPage(TvV1CatalogPage.Home)
                            TvRoute.Search -> openPage(TvV1CatalogPage.Search)
                            TvRoute.Watchlist -> openPage(TvV1CatalogPage.Watchlist)
                            TvRoute.Settings -> openPage(TvV1CatalogPage.Settings)
                            TvRoute.ProfileSelect -> openPage(TvV1CatalogPage.ProfileSelect)
                            else -> Unit
                        }
                    },
                )
                Box(modifier = androidx.compose.ui.Modifier.weight(1f).tvPageFocus(page)) {
                    when (page) {
                        TvV1CatalogPage.Home -> TvHomeScreen(
                            library = library,
                            serverOrigin = serverOrigin,
                            requestHeaders = authorization,
                            error = error ?: pagingError,
                            loading = loading,
                            focusMemory = focusMemory,
                            onAnime = { card -> openWork(card.id) },
                            v1ContinueWatching = continueWatching,
                            showV1Continue = showContinueWatching,
                            shelfOrder = homeShelfOrder,
                            serverRows = homeRows,
                            updateHint = updateHint,
                            onOpenUpdate = {
                                checkUpdateOnOpen = true
                                openPage(TvV1CatalogPage.Settings)
                            },
                            discoverFeeds = discoverHomeFeeds,
                            onDiscoverItem = { item -> openWork(item.workId.toString()) },
                            onDiscoverCatalogItem = { _, item ->
                                openWork(item.workId.toString(), item.seasonNumber)
                            },
                            onLoadMoreVideos = if (homeNextPage != null && !fetchingNextPage) {
                                { loadNextPage(TvV1CatalogPage.Home) }
                            } else null,
                            onContinueWork = { item ->
                                detailWorkId = item.workId
                                detailedTitle = item.title
                                playAsset(item.mediaAssetId)
                            },
                        )
                        TvV1CatalogPage.Watchlist -> {
                            if (error != null) {
                                TvV1ApiMessage(
                                    "Favoriten", requireNotNull(error),
                                    onRetry = { reload += 1 },
                                    onBack = { back() },
                                )
                            } else TvWatchlistScreen(
                                entries = watchlist,
                                supported = capabilities.hasModule("Library"),
                                continueWatching = emptyList(),
                                serverOrigin = serverOrigin,
                                requestHeaders = authorization,
                                focusMemory = focusMemory,
                                onOpenAnime = ::openWork,
                                onOpenVideoWork = ::openWork,
                                onLoadMore = if (watchlistNextPage != null && !fetchingNextPage) {
                                    { loadNextPage(TvV1CatalogPage.Watchlist) }
                                } else null,
                                pagingError = pagingError,
                                collections = collections,
                                selectedCollectionId = selectedCollectionId,
                                collectionError = collectionsError,
                                collectionLoading = loading,
                                serverSort = watchlistSort,
                                onServerSortChange = { requested ->
                                    if (requested != watchlistSort) {
                                        watchlistSort = requested
                                        watchlist = emptyList()
                                        watchlistNextPage = null
                                        pagingError = null
                                    }
                                },
                                onSelectCollection = { id ->
                                    if (id != selectedCollectionId) {
                                        selectedCollectionId = id
                                        watchlist = emptyList()
                                        watchlistNextPage = null
                                        pagingError = null
                                    }
                                },
                            )
                        }
                        else -> Unit
                    }
                }
            }
        }
                TvV1CatalogPage.Settings -> Row(modifier = androidx.compose.ui.Modifier.fillMaxSize()) {
            TvSidebar(
                selected = TvRoute.Settings,
                focusMemory = focusMemory,
                onSelect = { route ->
                    when (route) {
                        TvRoute.Home -> openPage(TvV1CatalogPage.Home)
                        TvRoute.Search -> openPage(TvV1CatalogPage.Search)
                        TvRoute.Watchlist -> openPage(TvV1CatalogPage.Watchlist)
                        TvRoute.ProfileSelect -> openPage(TvV1CatalogPage.ProfileSelect)
                        else -> Unit
                    }
                },
            )
            Box(modifier = androidx.compose.ui.Modifier.weight(1f).tvPageFocus(page)) {
                TvV1SettingsHost(
                    serverOrigin = serverOrigin,
                    error = error,
                    playbackExtras = playbackExtras,
                    onUnauthorized = onAuthenticationExpired,
                    onSwitchProfile = { openPage(TvV1CatalogPage.ProfileSelect) },
                    onSwitchAccount = onSwitchAccount,
                    onOpenStatistics = if (capabilities.hasModule("Statistics") &&
                        capabilities.hasPermission("profile.media.read")
                    ) {{ openPage(TvV1CatalogPage.Statistics) }} else null,
                    onOpenSessions = if (capabilities.hasPermission("session.self.read")) {
                        { openPage(TvV1CatalogPage.Sessions) }
                    } else null,
                    onSignOut = {
                        if (capabilities.hasPermission("session.self.logout")) {
                            error = null
                            settingsSignOutRequested = true
                        } else error = "Abmeldung ist für diese Session nicht freigegeben."
                    },
                    onChangeServer = onChangeServer,
                    checkOnOpen = checkUpdateOnOpen,
                )
            }
        }
        TvV1CatalogPage.Sessions -> TvV1SessionsScreen(
            api = profileApi,
            canManageSessions = capabilities.hasPermission("session.self.manage"),
            onUnauthorized = onAuthenticationExpired,
            onBack = ::back,
        )
        TvV1CatalogPage.Statistics -> TvV1StatisticsScreen(
            api = legacy,
            onOpenWork = { id -> openWork(id.toString()) },
            onUnauthorized = onAuthenticationExpired,
            onBack = ::back,
        )
        TvV1CatalogPage.ProfileSelect -> TvV1ProfilesScreen(
            api = profileApi,
            onSwitched = onProfileChanged,
            onBack = ::back,
            onUnauthorized = onAuthenticationExpired,
        )
        TvV1CatalogPage.Search -> Row(modifier = androidx.compose.ui.Modifier.fillMaxSize()) {
            TvSidebar(
                selected = TvRoute.Search,
                focusMemory = focusMemory,
                onSelect = { route ->
                    when (route) {
                        TvRoute.Home -> openPage(TvV1CatalogPage.Home)
                        TvRoute.Search -> openPage(TvV1CatalogPage.Search)
                        TvRoute.Watchlist -> openPage(TvV1CatalogPage.Watchlist)
                        TvRoute.Settings -> openPage(TvV1CatalogPage.Settings)
                        TvRoute.ProfileSelect -> openPage(TvV1CatalogPage.ProfileSelect)
                        else -> Unit
                    }
                },
            )
            Box(modifier = androidx.compose.ui.Modifier.weight(1f).tvPageFocus(page)) {
                if (error != null) {
                    TvV1ApiMessage("Suche", requireNotNull(error), { reload += 1 }, ::back)
                } else {
                    TvSearchScreen(
                        library = searchResults,
                        query = searchQuery,
                        selectedFilter = category,
                        serverOrigin = serverOrigin,
                        requestHeaders = authorization,
                        focusMemory = focusMemory,
                        onQueryChange = { searchQuery = it },
                        onFilterChange = { category = it },
                        onAnime = { card -> openWork(card.id) },
                        serverQueryResults = true,
                        pagingError = pagingError,
                        catalog = if (capabilities.hasModule("Library")) catalog else null,
                        onCatalogWork = { workId, season -> openWork(workId.toString(), season) },
                        onUnauthorized = onAuthenticationExpired,
                        onLoadMore = if (searchNextPage != null && !fetchingNextPage) {
                            { loadNextPage(TvV1CatalogPage.Search) }
                        } else null,
                    )
                }
            }
        }
        // Catalog results now live in Search, which also suggests popular titles while the query is empty.
        TvV1CatalogPage.Discover -> LaunchedEffect(Unit) { openPage(TvV1CatalogPage.Search) }
        TvV1CatalogPage.Details -> {
            when {
                error != null -> TvV1ApiMessage("Mediendetails", requireNotNull(error), { reload += 1 }, ::back)
                details != null -> {
                    Box(modifier = androidx.compose.ui.Modifier.fillMaxSize()) {
                        TvAnimeScreen(
                            anime = requireNotNull(details),
                            continueWatching = emptyList(),
                            focusMemory = focusMemory,
                            serverOrigin = serverOrigin,
                            requestHeaders = authorization,
                            onEpisode = { episode -> openEpisode(episode.id) },
                            onPlayEpisode = { episode ->
                                playAsset(detailAssetByUnit[episode.id], episode.id)
                            },
                            onBack = ::back,
                            isWatchlisted = isWatchlisted,
                            onOpenCredits = {
                                openPage(TvV1CatalogPage.Credits, workId = detailWorkId)
                            },
                            initialSeason = detailSeasonNumber,
                            requestContent = if (detailRequestable && capabilities.hasModule("Requests") &&
                                capabilities.hasPermission("profile.requests.update")
                            ) {{
                                TvV1RequestActions(
                                    catalog = catalog,
                                    workId = requireNotNull(detailWorkId),
                                    canRequest = true,
                                    onUnauthorized = onAuthenticationExpired,
                                )
                            }} else null,
                            specialEpisodes = fractionalEpisodes,
                            onPlaySpecialEpisode = { episode ->
                                playAsset(episode.playableMediaAssetId(), episode.id.toString())
                            },
                            onToggleWatchlist = if (
                                capabilities.hasPermission("profile.watchlist.update") && !watchlistBusy
                            ) {{
                                val targetWork = requireNotNull(detailWorkId)
                                val targetValue = !isWatchlisted
                                watchlistBusy = true
                                scope.launch {
                                    try {
                                        check(catalog.setWatchlisted(targetWork, targetValue)) {
                                            "Jularr hat die Watchlist-Änderung nicht bestätigt."
                                        }
                                        isWatchlisted = targetValue
                                        watchlistError = null
                                    } catch (failure: AppApiException) {
                                        if (failure.statusCode == 401) onAuthenticationExpired()
                                        else watchlistError = "Watchlist: ${failure.code} (HTTP ${failure.statusCode})"
                                    } catch (failure: Exception) {
                                        watchlistError = failure.message ?: "Watchlist-Änderung fehlgeschlagen."
                                    } finally { watchlistBusy = false }
                                }
                            }} else null,
                            onPlayMovie = if (playableMovieAssets.isNotEmpty() || movieAssetNextPage != null) {
                                {
                                    if (playableMovieAssets.size == 1 && movieAssetNextPage == null) {
                                        playAsset(playableMovieAssets.single().id)
                                    } else {
                                        openPage(TvV1CatalogPage.MovieEditions)
                                    }
                                }
                            } else null,
                        )
                        if (watchlistError != null) {
                            Text(
                                requireNotNull(watchlistError),
                                color = MaterialTheme.colorScheme.error,
                            )
                        }

                    }
                }
                !loading -> TvV1ApiMessage(
                    detailedTitle.ifEmpty { "Mediendetails" },
                    "Diese Medienart wird vom ursprünglichen TV-Videoplayer noch nicht unterstützt.",
                    onRetry = { reload += 1 },
                    onBack = ::back,
                )
                else -> TvV1Waiting("Mediendetails werden geladen …")
            }
        }
        TvV1CatalogPage.Episode -> {
            val episode = selectedWorkUnitId?.let(episodeByUnit::get)
            val work = details
            if (work == null || episode == null) {
                TvV1ApiMessage(
                    "Episodendetails", "Die Folge wurde nicht im aktuellen Work gefunden.",
                    onRetry = { back() }, onBack = ::back,
                )
            } else TvV1EpisodeDetailScreen(
                work = work,
                episode = episode,
                serverOrigin = serverOrigin,
                requestHeaders = authorization,
                onPlay = { playAsset(episode.playableMediaAssetId(), episode.id.toString()) },
                onBack = ::back,
            )
        }
        TvV1CatalogPage.Credits -> TvV1CreditsScreen(
            title = detailedTitle,
            credits = credits,
            loading = loading,
            error = error,
            serverOrigin = serverOrigin,
            requestHeaders = authorization,
            onPerson = { id ->
                selectedPersonId = id
                selectedPerson = null
                personWorks = emptyList()
                personWorksNextPage = null
                personWorksPagingError = null
                openPage(TvV1CatalogPage.Person, workId = detailWorkId, personId = id)
            },
            onRetry = { reload += 1 },
            onBack = ::back,
        )
        TvV1CatalogPage.Person -> TvV1PersonScreen(
            person = selectedPerson,
            works = personWorks,
            loading = loading,
            error = error,
            serverOrigin = serverOrigin,
            requestHeaders = authorization,
            onWork = { id -> openWork(id.toString()) },
            onRetry = { reload += 1 },
            onLoadMore = if (personWorksNextPage != null && !personWorksPagingBusy) ::loadMorePersonWorks else null,
            loadingMore = personWorksPagingBusy,
            pagingError = personWorksPagingError,
            onBack = ::back,
        )
        TvV1CatalogPage.MovieEditions -> Surface(modifier = Modifier.fillMaxSize(), colors = SurfaceDefaults.colors(containerColor = MaterialTheme.colorScheme.background)) {
            Column(
                modifier = Modifier.fillMaxSize().padding(32.dp),
                verticalArrangement = Arrangement.spacedBy(16.dp),
            ) {
                Text(tvString(R.string.tv_movie_version_title), style = MaterialTheme.typography.headlineLarge)
                Text(detailedTitle, style = MaterialTheme.typography.bodyLarge)
                LazyColumn(
                    modifier = Modifier.weight(1f).fillMaxWidth(),
                    verticalArrangement = Arrangement.spacedBy(12.dp),
                ) {
                    items(playableMovieAssets, key = { it.id }) { asset ->
                        Button(onClick = { playAsset(asset.id) }, modifier = Modifier.fillMaxWidth()) {
                            Text(
                                listOfNotNull(
                                    asset.height?.let { "${it}p" },
                                    asset.audioLanguages.takeIf { it.isNotEmpty() }?.joinToString(", "),
                                    asset.sizeBytes.takeIf { it > 0 }?.let { "${it / 1_000_000} MB" },
                                ).joinToString("   ").ifEmpty { "Version ${asset.id}" },
                            )
                        }
                    }
                    if (playableMovieAssets.isEmpty() && movieAssetNextPage != null) item {
                        Text(tvString(R.string.tv_movie_version_none))
                    }
                    if (movieAssetPagingBusy) item {
                        Text(tvString(R.string.tv_movie_version_loading))
                    }
                    movieAssetPagingError?.let { message -> item {
                        Text(message, color = MaterialTheme.colorScheme.error)
                    } }
                    if (movieAssetNextPage != null && !movieAssetPagingBusy) item {
                        Button(onClick = ::loadMoreMovieAssets) { Text(tvString(R.string.tv_movie_version_more)) }
                    }
                }
            }
        }
        TvV1CatalogPage.Player -> TvV1PlaybackHost(
            origin = serverOrigin,
            tokenStore = deviceSession.authenticatedTokenStore(),
            mediaAssetId = requireNotNull(selectedAssetId),
            title = detailedTitle,
            onExit = {
                back()
                reload += 1
            },
            onNavigateAsset = { asset ->
                // Neighbour IDs were looked up through /api/v1/playback/assets/{id}.
                // Never derive a WorkUnitId from the MediaAssetId or a fractional number.
                selectedAssetId = asset.mediaAssetId
                launchId = null
                detailWorkId = asset.workId
                selectedWorkUnitId = null
                selectedEpisodeId = null
                detailedTitle = tvV1PlaybackAssetTitle(asset)
                navigation = TvV1AppController.verifiedNeighbour(
                    navigation, asset.mediaAssetId, asset,
                )
            },
            onUnauthorized = onAuthenticationExpired,
            launchId = launchId,
        )
        TvV1CatalogPage.PlaybackPending -> TvV1ApiMessage(
            "Kein abspielbares Medium",
            "Für diese Episode (WorkUnit ${selectedEpisodeId.orEmpty()}) meldet Jularr noch kein abspielbares MediaAsset.",
            onRetry = null,
            onBack = ::back,
        )
    }
}

@Composable
private fun TvV1Waiting(message: String) {
    TvCenteredPanel("Jularr TV", message) {
        Text(message)
    }
}

@Composable
private fun TvV1ApiMessage(title: String, message: String, onRetry: (() -> Unit)?, onBack: () -> Unit) {
    TvCenteredPanel(title = title, description = message) {
        if (onRetry != null) Button(onClick = onRetry) { Text(tvString(R.string.tv_action_retry)) }
        Button(onClick = onBack) { Text(tvString(R.string.tv_action_back)) }
    }
}

/**
 * The page beside the rail takes the focus when it opens, so choosing a page in the rail lands in that page.
 * Pages that place their own first focus (a card, the search field) get a few frames to do so first.
 */
@Composable
internal fun Modifier.tvPageFocus(page: TvV1CatalogPage): Modifier {
    val requester = remember { androidx.compose.ui.focus.FocusRequester() }
    var hasFocus by remember { mutableStateOf(false) }
    LaunchedEffect(page) {
        repeat(12) {
            androidx.compose.runtime.withFrameNanos { }
            if (hasFocus) return@LaunchedEffect
        }
        runCatching { requester.requestFocus() }
    }
    return this
        .onFocusChanged { hasFocus = it.hasFocus }
        .focusRequester(requester)
        .focusGroup()
}
