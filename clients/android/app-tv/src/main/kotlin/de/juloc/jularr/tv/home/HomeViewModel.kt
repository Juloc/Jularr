package de.juloc.jularr.tv.home

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import de.juloc.jularr.tv.TvContentFilter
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
) : ViewModel(scope) {
    private val mutableState = MutableStateFlow(HomeUiState())
    private val unauthorizedEvents = Channel<Unit>(Channel.CONFLATED)
    private var data = HomeData()
    private var nextPage: Int? = null
    private var loadError: HomeError? = null
    private var moreError: HomeError? = null
    private var loadJob: Job? = null
    private var moreJob: Job? = null
    private var continueJob: Job? = null
    private var loaded = false
    private var closed = false

    val state: StateFlow<HomeUiState> = mutableState.asStateFlow()

    /** Fires once when the server no longer accepts this device. */
    val unauthorized: Flow<Unit> = unauthorizedEvents.receiveAsFlow()

    init {
        load()
    }

    fun setFilter(filter: TvContentFilter) {
        mutableState.update { it.copy(filter = filter) }
        publish()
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
            val stored = launch { showSnapshot() }
            var failed = false
            repository.load().collect { part ->
                if (part is HomePart.Failed && part.source != HomePart.Source.Feeds) failed = true
                if (part !is HomePart.Failed) stored.cancel()
                apply(part)
                publish()
            }
            loaded = true
            mutableState.update { it.copy(loading = false) }
            if (!failed && !closed) withContext(io) { snapshots.write(accountKey, data) }
        }
    }

    private suspend fun showSnapshot() {
        val snapshot = withContext(io) { snapshots.read(accountKey) } ?: return
        if (data.layout != null || closed) return
        data = snapshot
        publish()
    }

    private fun refreshContinue() {
        continueJob?.cancel()
        continueJob = viewModelScope.launch {
            val part = repository.refreshContinue()
            if (part is HomePart.Failed && part.error != HomeError.Unauthorized) return@launch
            val before = data
            apply(part)
            publish()
            val changed = data
            if (changed != before && !closed) withContext(io) { snapshots.write(accountKey, changed) }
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
            is HomePart.Failed -> when {
                part.error == HomeError.Unauthorized -> unauthorizedEvents.trySend(Unit)
                part.source == HomePart.Source.Feeds -> Unit
                part.error.isMore() -> moreError = part.error
                else -> loadError = part.error
            }
        }
    }

    private fun publish() {
        mutableState.update {
            it.copy(
                rows = HomeRows.build(data, it.filter),
                libraryEmpty = data.library.isEmpty(),
                canLoadMore = nextPage != null,
                error = loadError ?: moreError,
            )
        }
    }

    private fun HomeError.isMore() = (this as? HomeError.Api)?.more == true || (this as? HomeError.Other)?.more == true
}
