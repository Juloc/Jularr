package de.juloc.jularr.phone.home

import de.juloc.jularr.core.app.home.HomeCard
import de.juloc.jularr.core.app.home.HomeData
import de.juloc.jularr.core.app.home.HomePart
import de.juloc.jularr.core.app.home.HomeRepository
import de.juloc.jularr.core.app.home.HomeRow
import de.juloc.jularr.core.app.home.HomeRows
import de.juloc.jularr.core.app.home.HomeSnapshotStore
import de.juloc.jularr.core.app.home.requestCard
import de.juloc.jularr.core.app.home.with
import de.juloc.jularr.core.app.home.withMarks
import de.juloc.jularr.core.app.media.ContentFilter
import de.juloc.jularr.core.app.request.RequestsStore
import de.juloc.jularr.phone.session.TitleActions
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext

internal data class HomeUiState(
    val filter: ContentFilter = ContentFilter.ALL,
    val heroes: List<HomeCard> = emptyList(),
    val rows: List<HomeRow> = emptyList(),
    val loading: Boolean = true,
    /** The viewer pulled the page down and it is still being read. */
    val refreshing: Boolean = false,
    /** The server did not answer; what is shown is what was known. */
    val offline: Boolean = false,
)

/** Holds Home while the account is in use: it starts with the last known Home and replaces it with what the server says. */
internal class HomeViewModel(
    private val repository: HomeRepository,
    private val snapshots: HomeSnapshotStore,
    private val key: String,
    val requests: RequestsStore,
    private val titles: TitleActions,
    known: HomeData? = null,
) {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    private val mutable = MutableStateFlow(HomeUiState())
    val state: StateFlow<HomeUiState> = mutable.asStateFlow()

    private var data = HomeData()
    private var nextPage: Int? = null
    private var loaded = false
    private var loadJob: Job? = null
    private var moreJob: Job? = null
    private var continueJob: Job? = null
    private val saving = Mutex()

    init {
        if (known != null) {
            data = known
            publish()
        }
        load()
        scope.launch {
            requests.state.collect {
                val cards = it.titles.map(::requestCard)
                if (data.requested != cards) {
                    data = data.copy(requested = cards)
                    publish()
                }
            }
        }
    }

    fun setFilter(filter: ContentFilter) {
        mutable.update { it.copy(filter = filter) }
        publish(newHeroes = true)
    }

    fun retry() = load()

    fun refresh() {
        mutable.update { it.copy(refreshing = true) }
        load()
        scope.launch { requests.refresh() }
    }

    /** Called whenever the app returns to the front with Home on screen: quietly, or again after a failure. */
    fun onShown() {
        if (loadJob?.isActive == true) return
        if (!loaded || mutable.value.offline) load() else refreshContinue()
    }

    fun loadMore() {
        val page = nextPage ?: return
        if (moreJob?.isActive == true) return
        moreJob = scope.launch {
            val part = repository.libraryPage(page)
            if (part !is HomePart.Library) return@launch
            data = data.copy(library = (data.library + part.cards).distinctBy { it.key })
            nextPage = if (part.hasMore) page + 1 else null
            publish()
        }
    }

    /** Takes a title out of the continue row at once, and puts it back when the server does not confirm it. */
    fun hideContinue(workId: Long) {
        val before = data.continueItems
        data = data.copy(continueItems = before.filterNot { it.workId == workId })
        publish()
        scope.launch {
            if (repository.hideContinue(workId)) {
                save()
            } else {
                data = data.copy(continueItems = before)
                publish()
                titles.fail()
            }
        }
    }

    fun close() = scope.cancel()

    private fun load() {
        loadJob?.cancel()
        continueJob?.cancel()
        mutable.update { it.copy(loading = true, offline = false) }
        loadJob = scope.launch {
            if (data.layout == null) showSnapshot()
            var failed = false
            repository.load().collect { part ->
                if (part is HomePart.Failed) {
                    failed = failed || part.essential
                } else {
                    data = data.with(part)
                    if (part is HomePart.Library) nextPage = if (part.hasMore) 2 else null
                    publish()
                }
            }
            loaded = true
            mutable.update { it.copy(loading = false, refreshing = false, offline = failed) }
            if (!failed) save()
        }
    }

    private fun refreshContinue() {
        continueJob?.cancel()
        continueJob = scope.launch {
            val part = repository.continueWatching()
            if (part is HomePart.Failed) {
                mutable.update { it.copy(offline = true) }
                return@launch
            }
            val before = data
            data = data.with(part)
            publish()
            if (data != before) save()
        }
    }

    private suspend fun showSnapshot() {
        val snapshot = withContext(Dispatchers.IO) { snapshots.read(key) } ?: return
        data = snapshot.copy(requested = data.requested)
        publish()
    }

    /** One write at a time and always the newest data, so a slow write never brings an older state back. */
    private suspend fun save() = saving.withLock {
        val latest = data
        withContext(Dispatchers.IO) { snapshots.write(key, latest) }
    }

    /** The heroes are chosen while Home is loading or when the filter changes, and stay put otherwise. */
    private fun publish(newHeroes: Boolean = false) {
        val marked = data.withMarks()
        mutable.update {
            val heroes = if (newHeroes || it.heroes.isEmpty() || !loaded) HomeRows.heroes(marked, it.filter)
            else HomeRows.keepHeroes(it.heroes, data)
            it.copy(heroes = heroes, rows = HomeRows.build(marked, it.filter))
        }
    }
}
