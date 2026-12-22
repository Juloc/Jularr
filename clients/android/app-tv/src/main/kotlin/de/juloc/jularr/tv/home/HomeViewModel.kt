package de.juloc.jularr.tv.home

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import de.juloc.jularr.tv.TvContentFilter
import de.juloc.jularr.tv.TvPlaybackSaves
import de.juloc.jularr.tv.request.TvRequestsStore
import de.juloc.jularr.tv.request.withRequest
import de.juloc.jularr.tv.request.withRequests
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.receiveAsFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext

/**
 * Holds Home for as long as the viewer is signed in, so going to a title and back shows Home as it was.
 * It starts with the last known Home from the snapshot, replaces it with what the server says, and writes the snapshot anew.
 */
internal class HomeViewModel(
    private val repository: HomeRepository,
    private val snapshots: HomeSnapshotStore,
    private val accountKey: String,
    private val io: CoroutineDispatcher,
    scope: CoroutineScope,
    preloaded: HomeSnapshotPreload? = null,
    /** The profile's requests; the page on screen keeps them fresh. */
    val requests: TvRequestsStore? = null,
) : ViewModel(scope) {
    private val mutableState = MutableStateFlow(HomeUiState(canRemember = repository.canRemember, canRequest = repository.canRequest))
    private val unauthorizedEvents = Channel<Unit>(Channel.CONFLATED)
    private var data = HomeData()
    private var nextPage: Int? = null
    private var loadError: HomeError? = null
    private var moreError: HomeError? = null
    private val saving = Mutex()
    private var loadJob: Job? = null
    private var moreJob: Job? = null
    private var continueJob: Job? = null
    private var rememberJob: Job? = null
    private var toggleJob: Job? = null
    private var heroes: List<HomeCard> = emptyList()
    private var remembered: Map<Long, Boolean> = emptyMap()
    private var loaded = false
    private var closed = false
    private var snapshotKnown = false

    val state: StateFlow<HomeUiState> = mutableState.asStateFlow()

    /** Fires once when the server no longer accepts this device. */
    val unauthorized: Flow<Unit> = unauthorizedEvents.receiveAsFlow()

    init {
        preloaded?.takeIf { it.accountKey == accountKey }?.let { known ->
            snapshotKnown = true
            known.data?.let { data = it; publish() }
        }
        load()
        requests?.let { store ->
            viewModelScope.launch {
                store.cards.collect {
                    if (data.requested != it) {
                        data = data.copy(requested = it)
                        publish()
                    }
                }
            }
        }
    }

    fun setFilter(filter: TvContentFilter) {
        mutableState.update { it.copy(filter = filter) }
        publish(newHero = true)
    }

    fun retry() = load()

    /** Learns whether a title is on the watchlist, for a menu that is about to show it. */
    fun loadRemembered(workId: Long) {
        if (remembered.containsKey(workId) || !repository.canRemember || closed) return
        viewModelScope.launch { apply(repository.rememberedState(workId)) }
    }

    /** Remembers a title in the watchlist, or forgets it again. */
    fun toggleRemembered(workId: Long) {
        if (!mutableState.value.canRemember || toggleJob?.isActive == true || closed) return
        toggleJob = viewModelScope.launch {
            val current = remembered[workId] ?: (repository.rememberedState(workId) as? HomePart.Remembered)?.remembered ?: return@launch
            apply(repository.setRemembered(workId, !current))
        }
    }

    /** Takes a title out of the Continue row; its progress stays, and the server decides when it returns. */
    fun hideContinue(workId: Long) {
        if (closed) return
        viewModelScope.launch {
            if (!repository.hideContinue(workId)) return@launch
            data = data.copy(continueItems = data.continueItems.filterNot { (it.target as? HomeTarget.Resume)?.workId == workId })
            publish()
            save()
        }
    }

    /** Called whenever Home is shown again: refreshes Continue Watching quietly, or retries a load that failed. */
    fun onShown() {
        if (loadJob?.isActive == true || closed) return
        if (!loaded || loadError != null) load() else refreshContinue()
    }

    fun loadMore() {
        val page = nextPage ?: return
        if (moreJob?.isActive == true || closed) return
        moreError = null
        moreJob = viewModelScope.launch {
            val part = repository.libraryPage(page)
            if (part is HomePart.Library) {
                data = data.copy(library = (data.library + part.cards).distinctBy { it.key })
                nextPage = if (part.hasMore) page + 1 else null
            } else apply(part)
            publish()
        }
    }

    /** The viewer left this server or account: nothing of Home stays on the device. */
    fun forget() {
        closed = true
        loadJob?.cancel()
        moreJob?.cancel()
        continueJob?.cancel()
        snapshots.deleteAll()
    }

    private fun load() {
        loadJob?.cancel()
        loadError = null
        moreError = null
        mutableState.update { it.copy(loading = true) }
        loadJob = viewModelScope.launch {
            val stored = if (snapshotKnown) null else launch { showSnapshot() }
            snapshotKnown = false
            var failed = false
            TvPlaybackSaves.await()
            repository.load().collect { part ->
                if (part is HomePart.Failed && part.source.essential) failed = true
                if (part !is HomePart.Failed) stored?.cancel()
                apply(part)
                publish()
            }
            loaded = true
            mutableState.update { it.copy(loading = false) }
            if (!failed) save()
        }
    }

    /** One write at a time and always the newest data, so a slow write never brings an older state back. */
    private suspend fun save() = saving.withLock {
        if (!closed) withContext(io) { snapshots.write(accountKey, data) }
    }

    private suspend fun showSnapshot() {
        val snapshot = withContext(io) { snapshots.read(accountKey) } ?: return
        if (data.layout != null || closed) return
        data = snapshot.copy(requested = data.requested)
        publish()
    }

    private fun refreshContinue() {
        continueJob?.cancel()
        continueJob = viewModelScope.launch {
            TvPlaybackSaves.await()
            val part = repository.refreshContinue()
            if (part is HomePart.Failed && part.error != HomeError.Unauthorized) return@launch
            val before = data
            apply(part)
            publish()
            if (data != before) save()
        }
    }

    private fun apply(part: HomePart) {
        when (part) {
            is HomePart.Layout -> data = data.copy(layout = part.layout)
            is HomePart.Library -> {
                data = data.copy(library = part.cards)
                nextPage = if (part.hasMore) 2 else null
            }
            is HomePart.Continue -> data = data.copy(continueItems = part.cards)
            is HomePart.Feeds -> data = data.withFeeds(part.feeds, part.final, part.failed)
            is HomePart.Taste -> data = data.copy(taste = part.shelves)
            is HomePart.Languages -> data = data.copy(languages = part.languages)
            is HomePart.Remembered -> {
                remembered = remembered + (part.workId to part.remembered)
                mutableState.update { it.copy(remembered = remembered) }
            }
            is HomePart.Failed -> when {
                part.error == HomeError.Unauthorized -> unauthorizedEvents.trySend(Unit)
                !part.source.essential -> Unit
                part.more -> moreError = part.error
                else -> loadError = part.error
            }
        }
    }

    /** The heroes are chosen again while Home is still loading or when a filter changes, and stay put otherwise (their marks still follow). */
    private fun publish(newHero: Boolean = false) {
        val before = heroes.map { it.target }
        val marked = data.withMarks().withRequests()
        mutableState.update {
            heroes = if (newHero || heroes.isEmpty() || !loaded) HomeRows.heroes(marked, it.filter) else heroes.map(data.marker()).map { card -> card.withRequest(data.requested) }
            it.copy(
                heroes = heroes,
                rows = HomeRows.build(marked, it.filter),
                libraryEmpty = data.library.isEmpty(),
                canLoadMore = nextPage != null,
                error = loadError ?: moreError,
            )
        }
        if (heroes.map { it.target } != before) refreshRemembered()
    }

    private fun refreshRemembered() {
        rememberJob?.cancel()
        remembered = emptyMap()
        mutableState.update { it.copy(remembered = remembered) }
        val workIds = heroes.mapNotNull(::workIdOf)
        if (workIds.isEmpty() || !repository.canRemember || closed) return
        rememberJob = viewModelScope.launch {
            workIds.forEach { apply(repository.rememberedState(it)) }
        }
    }

    private fun workIdOf(card: HomeCard): Long? = (card.target as? HomeTarget.Work)?.workId
}
