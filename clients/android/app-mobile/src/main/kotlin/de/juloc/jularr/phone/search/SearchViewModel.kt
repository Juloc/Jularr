package de.juloc.jularr.phone.search

import androidx.compose.foundation.lazy.LazyListState
import androidx.compose.foundation.lazy.grid.LazyGridState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import de.juloc.jularr.core.app.grid.TitleGrid
import de.juloc.jularr.core.app.grid.TitlePage
import de.juloc.jularr.core.app.media.Answer
import de.juloc.jularr.core.app.request.RequestsStore
import de.juloc.jularr.core.app.search.Debounce
import de.juloc.jularr.core.app.search.RecentSearches
import de.juloc.jularr.core.app.search.ScopeGenres
import de.juloc.jularr.core.app.search.SearchFilters
import de.juloc.jularr.core.app.search.SearchRepository
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

internal data class SearchUi(
    /** The text the shown answer belongs to. */
    val asked: String = "",
    val filters: SearchFilters = SearchFilters(),
    val genres: ScopeGenres = emptyMap(),
    /** Only the viewer's own titles: no catalog outside answered. */
    val onlyOwn: Boolean = false,
)

/** Holds Search while the account is in use: the text, the filters, the answers and the last searches. */
internal class SearchViewModel(
    private val repository: SearchRepository,
    val requests: RequestsStore,
    private val recents: RecentSearches,
    private val key: String,
) {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    private val mutable = MutableStateFlow(SearchUi())
    val state: StateFlow<SearchUi> = mutable.asStateFlow()
    private val mutableRecent = MutableStateFlow<List<String>>(emptyList())
    val recent: StateFlow<List<String>> = mutableRecent.asStateFlow()

    /** What stands in the field. */
    var text by mutableStateOf("")
        private set

    var gridScroll = LazyGridState()
        private set
    var listScroll = LazyListState()
        private set

    val grid: TitleGrid = TitleGrid(scope) { page ->
        val now = mutable.value
        when (val answer = repository.page(now.asked, now.filters, page, now.genres) { grid.show(it) }) {
            is Answer.Failed -> answer
            is Answer.Ok -> {
                if (page == 1) mutable.value = mutable.value.copy(onlyOwn = answer.value.onlyOwn)
                Answer.Ok(TitlePage(answer.value.cards, answer.value.hasMore))
            }
        }
    }

    private val debounce = Debounce(scope) { ask(mutable.value.copy(asked = it)) }

    init {
        grid.restart()
        scope.launch { mutableRecent.value = withContext(Dispatchers.IO) { recents.read(key) } }
        scope.launch { mutable.value = mutable.value.copy(genres = repository.genres()) }
    }

    fun type(value: String) {
        text = value
        debounce.typed(value)
    }

    /** The keyboard's search key or a remembered search: at once. */
    fun submit(value: String) {
        text = value
        debounce.now(value)
        remember()
    }

    fun filter(filters: SearchFilters) {
        if (filters != mutable.value.filters) ask(mutable.value.copy(filters = filters))
    }

    /** A result was used, so the text was a search worth keeping. */
    fun remember() {
        val query = text.trim()
        if (query.isEmpty()) return
        scope.launch { mutableRecent.value = withContext(Dispatchers.IO) { recents.add(key, query) } }
    }

    fun onShown() {
        if (grid.state.value.error != null && grid.state.value.cards.isEmpty()) grid.retry()
    }

    fun close() = scope.cancel()

    private fun ask(next: SearchUi) {
        // Popular posters do not stay as results, and results not as popular ones.
        val keep = mutable.value.asked.isNotEmpty() && next.asked.isNotEmpty()
        mutable.value = next.copy(onlyOwn = false)
        gridScroll = LazyGridState()
        listScroll = LazyListState()
        grid.restart(keepCards = keep)
    }
}
