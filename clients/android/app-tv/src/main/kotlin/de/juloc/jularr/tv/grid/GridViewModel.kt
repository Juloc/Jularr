package de.juloc.jularr.tv.grid

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import de.juloc.jularr.tv.home.workId
import kotlinx.coroutines.CancellationException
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

/**
 * A paged list of titles that lives as long as the viewer is signed in, so a title and back shows the same list. Only the newest
 * request may answer. Coming back reads the pages shown again, quietly, because what is in a list changes elsewhere.
 */
internal class GridViewModel<F>(
    initial: F,
    private val source: GridSource<F>,
    scope: CoroutineScope,
    /** A title the profile no longer remembers leaves the list (the Favorites page). */
    private val dropForgotten: Boolean = false,
) : ViewModel(scope) {
    private val mutableState = MutableStateFlow(GridUiState(initial, canRemember = source.canRemember))
    private val unauthorizedEvents = Channel<Unit>(Channel.CONFLATED)
    private var generation = 0
    private var pages = 0
    private var requestJob: Job? = null
    private var moreJob: Job? = null
    private var optionsJob: Job? = null
    private var toggleJob: Job? = null
    private var closed = false
    private var started = false

    val state: StateFlow<GridUiState<F>> = mutableState.asStateFlow()

    /** Fires once when the server no longer accepts this device. */
    val unauthorized: Flow<Unit> = unauthorizedEvents.receiveAsFlow()

    fun onShown() {
        if (closed) return
        if (!started) {
            started = true
            loadOptions()
            request()
            return
        }
        val now = mutableState.value
        if (now.loading) return
        if (now.error != null) retry() else refresh()
    }

    fun setFilter(filter: F) {
        if (filter == mutableState.value.filter) return
        mutableState.update { it.copy(filter = filter) }
        loadOptions()
        request()
    }

    fun retry() {
        loadOptions()
        request()
    }

    fun loadMore() {
        val now = mutableState.value
        if (closed || !now.canLoadMore || now.loading || moreJob?.isActive == true) return
        val id = generation
        val page = pages + 1
        moreJob = viewModelScope.launch {
            val part = try {
                source.page(now.filter, page)
            } catch (cancel: CancellationException) {
                throw cancel
            } catch (failure: GridException) {
                if (failure.error == GridError.Unauthorized) unauthorizedEvents.trySend(Unit)
                return@launch // Scrolling to the end again asks again.
            }
            if (id != generation) return@launch
            pages = page
            show(part.items, part.hasMore, keep = true)
        }
    }

    fun toggleRemembered(workId: Long) {
        if (!source.canRemember || toggleJob?.isActive == true || closed) return
        val wanted = mutableState.value.remembered[workId] != true
        toggleJob = viewModelScope.launch {
            val value = source.setRemembered(workId, wanted) ?: return@launch
            mutableState.update {
                val cards = if (dropForgotten && !value) it.cards.filterNot { card -> card.target.workId() == workId } else it.cards
                it.copy(cards = cards, remembered = it.remembered + (workId to value))
            }
        }
    }

    /** The viewer left this server or account. */
    fun forget() {
        closed = true
        requestJob?.cancel()
        moreJob?.cancel()
        optionsJob?.cancel()
    }

    private fun show(items: List<GridItem>, hasMore: Boolean, keep: Boolean) = mutableState.update {
        val cards = items.map { item -> item.card }
        it.copy(
            cards = (if (keep) it.cards + cards else cards).distinctBy { card -> card.key },
            remembered = it.remembered + items.mapNotNull { item -> item.card.target.workId()?.let { id -> id to item.remembered } },
            loading = false, loaded = true, error = null, canLoadMore = hasMore,
        )
    }

    private fun loadOptions() {
        optionsJob?.cancel()
        val filter = mutableState.value.filter
        optionsJob = viewModelScope.launch {
            val options = source.options(filter)
            mutableState.update { it.copy(options = options) }
        }
    }

    private fun request() {
        requestJob?.cancel()
        moreJob?.cancel()
        val id = ++generation
        pages = 0
        mutableState.update { it.copy(loading = true, error = null) }
        val filter = mutableState.value.filter
        requestJob = viewModelScope.launch {
            try {
                val part = source.page(filter, 1)
                if (id != generation) return@launch
                pages = 1
                show(part.items, part.hasMore, keep = false)
            } catch (cancel: CancellationException) {
                throw cancel
            } catch (failure: GridException) {
                if (id != generation) return@launch
                if (failure.error == GridError.Unauthorized) unauthorizedEvents.trySend(Unit)
                mutableState.update { it.copy(cards = emptyList(), loading = false, loaded = true, canLoadMore = false, error = failure.error) }
            }
        }
    }

    private fun refresh() {
        if (moreJob?.isActive == true || pages == 0) return
        val id = generation
        val filter = mutableState.value.filter
        val shown = pages
        requestJob = viewModelScope.launch {
            val items = mutableListOf<GridItem>()
            var hasMore = false
            try {
                for (page in 1..shown) {
                    val part = source.page(filter, page)
                    items += part.items
                    hasMore = part.hasMore
                    if (!hasMore) break
                }
            } catch (cancel: CancellationException) {
                throw cancel
            } catch (failure: GridException) {
                if (failure.error == GridError.Unauthorized) unauthorizedEvents.trySend(Unit)
                return@launch // What is shown stays.
            }
            if (id == generation) show(items, hasMore, keep = false)
        }
    }
}
