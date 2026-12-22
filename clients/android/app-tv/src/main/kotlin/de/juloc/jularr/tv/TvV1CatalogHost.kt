package de.juloc.jularr.tv

import kotlinx.coroutines.withContext
import kotlinx.coroutines.Dispatchers
import de.juloc.jularr.core.update.UpdatePreferences
import de.juloc.jularr.core.update.UpdateManager
import de.juloc.jularr.core.update.UpdateCheckResult
import de.juloc.jularr.core.update.AppVariant
import androidx.activity.compose.BackHandler
import androidx.compose.foundation.focusGroup
import androidx.compose.foundation.layout.Box
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.focus.focusRestorer
import de.juloc.jularr.tv.favorites.FavoritesRepository
import de.juloc.jularr.tv.favorites.FavoritesRoute
import de.juloc.jularr.tv.grid.GridViewModel
import de.juloc.jularr.tv.grid.rememberGridViewModel
import de.juloc.jularr.tv.library.LibraryFilter
import de.juloc.jularr.tv.library.LibraryRepository
import de.juloc.jularr.tv.library.LibraryRoute
import androidx.compose.ui.focus.onFocusChanged
import androidx.compose.foundation.lazy.items
import androidx.compose.ui.Modifier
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
import androidx.tv.material3.Text
import de.juloc.jularr.core.api.AppApiException
import de.juloc.jularr.core.api.catalog.HttpTvCatalogV1Client
import de.juloc.jularr.core.api.playback.HttpTvCompanionV1Client
import de.juloc.jularr.core.api.playback.TvCompanionV1Client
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
import de.juloc.jularr.core.model.InstanceCapabilities
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.delay
import kotlinx.coroutines.isActive
import de.juloc.jularr.tv.details.DetailsNavigation
import de.juloc.jularr.tv.details.DetailsRoute
import de.juloc.jularr.tv.details.DetailsError
import de.juloc.jularr.tv.details.DetailsPlay
import de.juloc.jularr.tv.details.rememberDetailsModels
import de.juloc.jularr.tv.home.HomeRoute
import de.juloc.jularr.tv.home.HomeSnapshotPreload
import de.juloc.jularr.tv.home.HomeTarget
import de.juloc.jularr.tv.home.rememberHomeViewModel
import de.juloc.jularr.tv.request.TvRequestsStore
import de.juloc.jularr.tv.search.SearchRoute
import de.juloc.jularr.tv.search.rememberSearchViewModel
import kotlinx.coroutines.launch

/**
 * Transitional data host for the *original* TV Compose screens, not a replacement TV design.
 * /api/v1 never goes through the old cookie-based TvAppController or TvClientFlow.
 * Media3 playback is owned by TvV1PlaybackHost; this host only navigates between surfaces.
 */
@Composable
internal fun TvV1CatalogHost(
    serverOrigin: String,
    capabilities: InstanceCapabilities,
    deviceSession: TvV1DeviceSession,
    onAuthenticationExpired: () -> Unit,
    onProfileChanged: () -> Unit,
    onSignedOut: () -> Unit,
    onChangeServer: () -> Unit,
    onSwitchAccount: () -> Unit,
    homeSnapshot: HomeSnapshotPreload?,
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
    val playbackExtras = remember(serverOrigin, deviceSession) {
        HttpTvV1PlaybackExtrasClient(serverOrigin, deviceSession.authenticatedTokenStore())
    }
    val requests = remember(serverOrigin, deviceSession.accountKey, capabilities, catalog) { TvRequestsStore(catalog, capabilities) }
    val home = rememberHomeViewModel(serverOrigin, deviceSession.accountKey, catalog, flow, capabilities, playbackExtras, homeSnapshot, requests)
    val detailModels = rememberDetailsModels(serverOrigin, deviceSession.accountKey, catalog, capabilities, playbackExtras)
    val search = rememberSearchViewModel(serverOrigin, deviceSession.accountKey, catalog, flow, capabilities, playbackExtras)
    val languages: suspend () -> TvLanguages = {
        val preferences = playbackExtras.preferences()
        TvLanguages.of(preferences.audioLanguage, preferences.subtitleLanguage, preferences.profileLanguage)
    }
    val library = rememberGridViewModel(serverOrigin, deviceSession.accountKey, capabilities) { modelScope ->
        GridViewModel(LibraryFilter(), LibraryRepository(catalog, capabilities, languages), modelScope)
    }
    val favorites = rememberGridViewModel(serverOrigin, deviceSession.accountKey, capabilities) { modelScope ->
        GridViewModel(Unit, FavoritesRepository(catalog, capabilities, languages), modelScope, dropForgotten = true)
    }
    // The account's first letter for the side menu.
    var accountName by remember(serverOrigin) { mutableStateOf<String?>(null) }
    LaunchedEffect(profileApi, capabilities) {
        if (!capabilities.hasPermission("session.profile.read")) return@LaunchedEffect
        try {
            accountName = profileApi.profiles().firstOrNull()?.displayName
        } catch (cancel: CancellationException) {
            throw cancel
        } catch (_: Exception) {
            // Without the name the menu shows its account icon.
        }
    }
    val expireSession = remember(home, onAuthenticationExpired) { { home.forget(); onAuthenticationExpired() } }
    LaunchedEffect(home) { home.unauthorized.collect { expireSession() } }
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
    val requestFailedText = tvString(R.string.tv_details_request_failed)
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
    var reload by remember(serverOrigin) { mutableIntStateOf(0) }
    var loading by remember(serverOrigin) { mutableStateOf(false) }
    var settingsSignOutRequested by remember(serverOrigin) { mutableStateOf(false) }
    var error by remember(serverOrigin) { mutableStateOf<String?>(null) }
    var checkUpdateOnOpen by remember(serverOrigin) { mutableStateOf(false) }
    // Only the visit opened from the hint checks at once; Settings opened normally keeps its once-a-day rule.
    LaunchedEffect(page) { if (page != TvV1CatalogPage.Settings) checkUpdateOnOpen = false }
    var detailSeasonNumber by remember(serverOrigin) { mutableStateOf<Int?>(null) }
    var detailedTitle by remember(serverOrigin) { mutableStateOf("") }
    var credits by remember(serverOrigin) { mutableStateOf<List<TvWorkCreditV1>>(emptyList()) }
    var selectedPersonId by remember(serverOrigin) { mutableStateOf<Long?>(null) }
    var selectedPerson by remember(serverOrigin) { mutableStateOf<TvPersonV1?>(null) }
    var personWorks by remember(serverOrigin) { mutableStateOf<List<TvWorkCardV1>>(emptyList()) }
    var personWorksNextPage by remember(serverOrigin) { mutableStateOf<Int?>(null) }
    var personWorksPagingBusy by remember(serverOrigin) { mutableStateOf(false) }
    var personWorksPagingError by remember(serverOrigin) { mutableStateOf<String?>(null) }
    var detailWorkId by remember(serverOrigin) { mutableStateOf<Long?>(null) }
    var selectedWorkUnitId by remember(serverOrigin) { mutableStateOf<Long?>(null) }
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
        selectedWorkUnitId = null
        selectedEpisodeId = null
        error = null
        navigation = TvV1AppController.work(navigation, workId)
    }

    /** Plays what the detail page's play button would; without a file, or when it cannot be read, the details open. */
    fun playWork(workId: Long) {
        val before = navigation
        scope.launch {
            val title = detailModels.toPlay(workId)
            if (title.error == DetailsError.Unauthorized) {
                expireSession()
                return@launch
            }
            // The viewer went somewhere else meanwhile: nothing may start over their head.
            if (navigation != before) return@launch
            val play = title.play
            val asset = when (play) {
                is DetailsPlay.Episode -> play.episode.mediaAssetId
                is DetailsPlay.Movie -> play.assetId
                DetailsPlay.Nothing, null -> null
            }
            if (asset == null) return@launch openWork(workId.toString())
            detailWorkId = workId
            playAsset(asset, (play as? DetailsPlay.Episode)?.episode?.id?.toString())
        }
    }

    /** "Load only" asks and stays; "load and play" also opens the title and starts it once it is there. */
    fun loadWork(workId: Long, andPlay: Boolean, failedText: String) {
        val before = navigation
        scope.launch {
            val asked = detailModels.request(workId)
            if (!andPlay) {
                if (!asked) error = failedText
                requests.refresh()
                return@launch
            }
            if (navigation != before) return@launch
            if (asked) detailModels.of(workId).playWhenReady()
            openWork(workId.toString())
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
                if (failure.statusCode == 401) expireSession()
                else personWorksPagingError = "Filmografie: ${failure.code} (HTTP ${failure.statusCode})"
            } catch (failure: Exception) {
                personWorksPagingError = failure.message ?: "Weitere Werke konnten nicht geladen werden."
            } finally { personWorksPagingBusy = false }
        }
    }

    fun back() {
        error = null
        val restored = TvV1AppController.back(navigation)
        navigation = restored
        val restoredWorkId = restored.current.workId
        if (restoredWorkId != null && restoredWorkId != detailWorkId) {
            detailWorkId = restoredWorkId
        }
        restored.current.personId?.let { selectedPersonId = it }
        restored.current.workUnitId?.let { selectedWorkUnitId = it }
    }

    androidx.compose.runtime.LaunchedEffect(settingsSignOutRequested) {
        if (settingsSignOutRequested) {
            try {
                profileApi.signOut()
                home.forget()
                onSignedOut()
            } catch (failure: Exception) {
                if (failure is AppApiException && failure.statusCode == 401) expireSession()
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
                    expireSession()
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

    LaunchedEffect(serverOrigin, page, detailWorkId, selectedPersonId, reload) {
        error = null
        loading = true
        try {
            when (page) {
                TvV1CatalogPage.Search, TvV1CatalogPage.Library, TvV1CatalogPage.Watchlist -> Unit // These load and page themselves.
                TvV1CatalogPage.Details, TvV1CatalogPage.Episode -> Unit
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
                TvV1CatalogPage.Home, TvV1CatalogPage.PlaybackPending, TvV1CatalogPage.Player,
                TvV1CatalogPage.MovieEditions, TvV1CatalogPage.Settings,
                TvV1CatalogPage.ProfileSelect, TvV1CatalogPage.Discover,
                TvV1CatalogPage.Statistics, TvV1CatalogPage.Sessions -> Unit
            }
        } catch (cancel: CancellationException) {
            throw cancel
        } catch (failure: AppApiException) {
            if (failure.statusCode == 401) {
                expireSession()
                return@LaunchedEffect
            }
            error = "Jularr-API: ${failure.code} (HTTP ${failure.statusCode})"
        } catch (failure: Exception) {
            error = failure.message ?: "Die Medien konnten nicht geladen werden."
        } finally {
            loading = false
        }
    }

    val authorization = deviceSession.authenticatedTokenStore().current
        ?.let { mapOf("Authorization" to "Bearer $it") }.orEmpty()

    /** A page beside the side menu; the menu stays while its pages change. */
    @Composable
    fun WithSidebar(selected: TvRoute, content: @Composable () -> Unit) {
        Row(modifier = androidx.compose.ui.Modifier.fillMaxSize()) {
            TvSidebar(
                selected = selected,
                focusMemory = focusMemory,
                accountName = accountName,
                onSelect = { route ->
                    openPage(
                        when (route) {
                            TvRoute.Home -> TvV1CatalogPage.Home
                            TvRoute.Search -> TvV1CatalogPage.Search
                            TvRoute.Library -> TvV1CatalogPage.Library
                            TvRoute.Watchlist -> TvV1CatalogPage.Watchlist
                            TvRoute.Settings -> TvV1CatalogPage.Settings
                            TvRoute.ProfileSelect -> TvV1CatalogPage.ProfileSelect
                        },
                    )
                },
            )
            Box(modifier = androidx.compose.ui.Modifier.weight(1f).tvPageFocus(page)) { content() }
        }
    }

    val openTitle: (HomeTarget) -> Unit = { target ->
        when (target) {
            is HomeTarget.Work -> openWork(target.workId.toString(), target.seasonNumber)
            is HomeTarget.Resume -> openWork(target.workId.toString())
        }
    }

    when (page) {
        TvV1CatalogPage.Home, TvV1CatalogPage.Library, TvV1CatalogPage.Watchlist -> {
            val selected = when (page) {
                TvV1CatalogPage.Home -> TvRoute.Home
                TvV1CatalogPage.Library -> TvRoute.Library
                else -> TvRoute.Watchlist
            }
            WithSidebar(selected) {
                when (page) {
                    TvV1CatalogPage.Home -> HomeRoute(
                        viewModel = home,
                        serverOrigin = serverOrigin,
                        requestHeaders = authorization,
                        focusMemory = focusMemory,
                        notice = error,
                        updateHint = updateHint,
                        onOpenUpdate = {
                            checkUpdateOnOpen = true
                            openPage(TvV1CatalogPage.Settings)
                        },
                        onOpen = { target ->
                            when (target) {
                                is HomeTarget.Work -> openWork(target.workId.toString(), target.seasonNumber)
                                is HomeTarget.Resume -> {
                                    detailWorkId = target.workId
                                    detailedTitle = target.title
                                    playAsset(target.mediaAssetId)
                                }
                            }
                        },
                        onPlay = ::playWork,
                        onLoad = { workId, andPlay -> loadWork(workId, andPlay, requestFailedText) },
                    )
                    TvV1CatalogPage.Library -> LibraryRoute(library, serverOrigin, authorization, focusMemory, openTitle, ::playWork, expireSession)
                    else -> FavoritesRoute(
                        favorites, serverOrigin, authorization, focusMemory, openTitle, ::playWork, expireSession,
                        requests = requests,
                        canRequest = capabilities.hasModule("Requests") && capabilities.hasPermission("profile.requests.update"),
                        onLoad = { workId, andPlay -> loadWork(workId, andPlay, requestFailedText) },
                    )
                }
            }
        }
        TvV1CatalogPage.Settings -> WithSidebar(TvRoute.Settings) {
            TvV1SettingsHost(
                serverOrigin = serverOrigin,
                error = error,
                playbackExtras = playbackExtras,
                onUnauthorized = expireSession,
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
                onChangeServer = { home.forget(); onChangeServer() },
                checkOnOpen = checkUpdateOnOpen,
            )
        }
        TvV1CatalogPage.Sessions -> TvV1SessionsScreen(
            api = profileApi,
            canManageSessions = capabilities.hasPermission("session.self.manage"),
            onUnauthorized = expireSession,
            onBack = ::back,
        )
        TvV1CatalogPage.Statistics -> TvV1StatisticsScreen(
            api = legacy,
            onOpenWork = { id -> openWork(id.toString()) },
            onUnauthorized = expireSession,
            onBack = ::back,
        )
        TvV1CatalogPage.ProfileSelect -> TvV1ProfilesScreen(
            api = profileApi,
            onSwitched = { home.forget(); onProfileChanged() },
            onBack = ::back,
            onUnauthorized = expireSession,
        )
        TvV1CatalogPage.Search -> WithSidebar(TvRoute.Search) {
            SearchRoute(
                viewModel = search,
                serverOrigin = serverOrigin,
                requestHeaders = authorization,
                focusMemory = focusMemory,
                onOpen = openTitle,
                onPlay = ::playWork,
                onUnauthorized = expireSession,
            )
        }
        // Catalog results now live in Search, which also suggests popular titles while the query is empty.
        TvV1CatalogPage.Discover -> LaunchedEffect(Unit) { openPage(TvV1CatalogPage.Search) }
        TvV1CatalogPage.Details -> {
            val workId = navigation.current.workId
            if (workId == null) LaunchedEffect(Unit) { back() } else {
                val model = remember(detailModels, workId) { detailModels.of(workId) }
                LaunchedEffect(model) { model.unauthorized.collect { expireSession() } }
                LaunchedEffect(model, detailSeasonNumber) {
                    detailSeasonNumber?.let(model::chooseSeason)
                    detailSeasonNumber = null
                }
                DetailsRoute(
                    model = model,
                    workId = workId,
                    serverOrigin = serverOrigin,
                    requestHeaders = authorization,
                    focusMemory = focusMemory,
                    navigation = DetailsNavigation(
                        onPlay = { assetId, episodeId ->
                            detailedTitle = model.state.value.head?.title.orEmpty()
                            playAsset(assetId, episodeId?.toString())
                        },
                        onOpenWork = { id -> openWork(id.toString()) },
                        onOpenPerson = { id ->
                            selectedPersonId = id
                            selectedPerson = null
                            personWorks = emptyList()
                            personWorksNextPage = null
                            personWorksPagingError = null
                            openPage(TvV1CatalogPage.Person, workId = detailWorkId, personId = id)
                        },
                    ),
                )
            }
        }
        // The details page has no separate episode or versions pages any more: it plays and chooses in place.
        TvV1CatalogPage.Episode, TvV1CatalogPage.MovieEditions -> LaunchedEffect(Unit) { back() }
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
            onUnauthorized = expireSession,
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
    // Coming back from the side menu, the remote returns to what it left.
    return this
        .onFocusChanged { hasFocus = it.hasFocus }
        .focusRequester(requester)
        .focusRestorer()
        .focusGroup()
}
