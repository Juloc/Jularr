package de.juloc.jularr.phone.library

import androidx.compose.foundation.lazy.grid.LazyGridState
import de.juloc.jularr.core.app.grid.TitleGrid
import de.juloc.jularr.core.app.library.LibraryQuery
import de.juloc.jularr.core.app.library.LibraryRepository
import de.juloc.jularr.core.app.request.RequestsStore
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.launch

private const val STALE_MS = 5 * 60_000L

/** Holds the library while the account is in use, with its filters and its scroll place. */
internal class LibraryViewModel(private val repository: LibraryRepository, val requests: RequestsStore) {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    private val mutableQuery = MutableStateFlow(LibraryQuery())
    val query: StateFlow<LibraryQuery> = mutableQuery.asStateFlow()
    private val mutableGenres = MutableStateFlow<List<String>>(emptyList())
    val genres: StateFlow<List<String>> = mutableGenres.asStateFlow()

    val grid = TitleGrid(scope) { repository.page(mutableQuery.value, it) }

    /** A new one for every question, so a new list starts at the top. */
    var scroll = LazyGridState()
        private set

    private var genreJob: Job? = null
    private var readAt = 0L

    init {
        start()
        loadGenres()
    }

    fun choose(next: LibraryQuery) {
        val before = mutableQuery.value
        if (next == before) return
        scroll = LazyGridState()
        mutableQuery.value = next
        start()
        if (next.type != before.type) loadGenres()
    }

    /** Back on screen: after a while the shown pages are read again, quietly. */
    fun onShown() {
        if (mutableGenres.value.isEmpty()) loadGenres()
        if (System.currentTimeMillis() - readAt < STALE_MS && grid.state.value.error == null) return
        readAt = System.currentTimeMillis()
        grid.refresh()
    }

    fun close() = scope.cancel()

    private fun start() {
        readAt = System.currentTimeMillis()
        grid.restart()
    }

    private fun loadGenres() {
        genreJob?.cancel()
        genreJob = scope.launch {
            mutableGenres.value = emptyList()
            mutableGenres.value = repository.genres(mutableQuery.value)
        }
    }
}
