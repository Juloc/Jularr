package de.juloc.jularr.tv.search

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import de.juloc.jularr.tv.TvContentFilter
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.receiveAsFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch

/**
 * Holds Search for as long as the viewer is signed in, so a title and back shows the same results. Typing waits a moment; every
 * change starts a new request and only the newest request may answer. Until it does, the cards shown are the last ones.
 */
internal class SearchViewModel(
    private val source: SearchSource,
    scope: CoroutineScope,
    private val debounceMillis: Long = TYPING_WAIT_MILLIS,
    thisYear: Int = java.util.Calendar.getInstance().get(java.util.Calendar.YEAR),
) : ViewModel(scope) {
    private val mutableState = MutableStateFlow(SearchUiState(years = SearchLogic.years(thisYear), canRemember = source.canRemember))
    private val unauthorizedEvents = Channel<Unit>(Channel.CONFLATED)
    private var known: Map<SearchScope, SearchOptions> = emptyMap()
    private var generation = 0
    private var nextPage: Int? = null
    private var requestJob: Job? = null
    private var moreJob: Job? = null
    private var optionsJob: Job? = null
    private var toggleJob: Job? = null
    private var typing = false
    private var closed = false
    private var started = false

    val state: StateFlow<SearchUiState> = mutableState.asStateFlow()

    /** Fires once when the server no longer accepts this device. */
    val unauthorized: Flow<Unit> = unauthorizedEvents.receiveAsFlow()

    fun setQuery(text: String) {
        if (text == mutableState.value.query) return
        mutableState.update { it.copy(query = text) }
        typing = true
        request(debounceMillis)
    }

    /** The keyboard's search key: no more waiting for a pause in typing. */
    fun submit() {
        if (typing) request(wait = 0)
    }

    fun setType(type: TvContentFilter) = change { it.copy(type = type) }
    fun setGenre(genre: Int?) = change { it.copy(genre = genre) }
    fun setYear(year: Int?) = change { it.copy(year = year) }
    fun setCountry(country: String?) = change { it.copy(country = country) }
    fun setSort(sort: Int?) = change { it.copy(sort = sort?.takeIf { id -> id != SortId.POPULARITY }) }
    fun reset() = change { it.cleared() }

    fun retry() {
        if (known.isEmpty()) loadOptions()
        request(wait = 0)
    }

    /**
     * Called whenever Search is shown. The first time it starts the first load, so a viewer who never opens Search costs the server
     * nothing; after that the results stay as they were and only a failed load is tried again.
     */
    fun onShown() {
        if (closed) return
        if (!started) {
            started = true
            loadOptions()
            request(wait = 0)
            return
        }
        val now = mutableState.value
        if (now.error != null && !now.loading) retry()
    }

    fun loadMore() {
        val page = nextPage ?: return
        val now = mutableState.value
        if (closed || now.loading || moreJob?.isActive == true) return
        val id = generation
        val options = known
        moreJob = viewModelScope.launch {
            val part = try {
                source.page(now.query, now.filters, page, options)
            } catch (cancel: CancellationException) {
                throw cancel
            } catch (_: SearchException) {
                return@launch // Scrolling to the end again asks again.
            }
            if (id != generation) return@launch
            nextPage = if (part.hasMore) page + 1 else null
            mutableState.update { it.copy(cards = (it.cards + part.cards).distinctBy { card -> card.key }, canLoadMore = part.hasMore) }
        }
    }

    fun loadRemembered(workId: Long) {
        if (mutableState.value.remembered.containsKey(workId) || !source.canRemember || closed) return
        viewModelScope.launch { source.rememberedState(workId)?.let { remember(workId, it) } }
    }

    fun toggleRemembered(workId: Long) {
        if (!source.canRemember || toggleJob?.isActive == true || closed) return
        toggleJob = viewModelScope.launch {
            val current = mutableState.value.remembered[workId] ?: source.rememberedState(workId) ?: return@launch
            source.setRemembered(workId, !current)?.let { remember(workId, it) }
        }
    }

    /** The viewer left this server or account. */
    fun forget() {
        closed = true
        requestJob?.cancel()
        moreJob?.cancel()
        optionsJob?.cancel()
    }

    private fun remember(workId: Long, value: Boolean) = mutableState.update { it.copy(remembered = it.remembered + (workId to value)) }

    private fun change(block: (SearchFilters) -> SearchFilters) {
        val chosen = block(mutableState.value.filters)
        val options = SearchLogic.options(chosen.type, known)
        val next = SearchLogic.clamp(chosen, options)
        if (next == mutableState.value.filters) return
        mutableState.update { it.copy(filters = next, options = options) }
        request(wait = 0)
    }

    private fun loadOptions() {
        optionsJob?.cancel()
        optionsJob = viewModelScope.launch {
            val answer = source.options()
            if (answer.isEmpty()) return@launch
            known = answer
            mutableState.update { it.copy(options = SearchLogic.options(it.filters.type, answer)) }
        }
    }

    private fun request(wait: Long) {
        requestJob?.cancel()
        moreJob?.cancel()
        val id = ++generation
        mutableState.update { it.copy(loading = true, error = null) }
        val now = mutableState.value
        val options = known
        requestJob = viewModelScope.launch {
            if (wait > 0) delay(wait)
            typing = false
            try {
                val part = source.page(now.query, now.filters, 1, options)
                if (id != generation) return@launch
                nextPage = if (part.hasMore) 2 else null
                mutableState.update {
                    it.copy(cards = part.cards.distinctBy { card -> card.key }, loading = false, loaded = true, canLoadMore = part.hasMore, onlyOwn = part.onlyOwn, error = null)
                }
            } catch (cancel: CancellationException) {
                throw cancel
            } catch (failure: SearchException) {
                if (id != generation) return@launch
                nextPage = null
                if (failure.error == SearchError.Unauthorized) unauthorizedEvents.trySend(Unit)
                mutableState.update { it.copy(cards = emptyList(), loading = false, loaded = true, canLoadMore = false, onlyOwn = false, error = failure.error) }
            }
        }
    }

    private companion object {
        const val TYPING_WAIT_MILLIS = 300L
    }
}
