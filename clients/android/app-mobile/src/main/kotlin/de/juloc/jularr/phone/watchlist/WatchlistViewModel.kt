package de.juloc.jularr.phone.watchlist

import androidx.compose.foundation.lazy.grid.LazyGridState
import de.juloc.jularr.core.app.grid.TitleGrid
import de.juloc.jularr.core.app.request.RequestsStore
import de.juloc.jularr.core.app.watchlist.WatchlistRepository
import de.juloc.jularr.core.app.watchlist.WatchlistView
import de.juloc.jularr.phone.session.TitleActions
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.launch

/** Holds the watchlist while the account is in use. */
internal class WatchlistViewModel(
    private val repository: WatchlistRepository,
    val requests: RequestsStore,
    private val titles: TitleActions,
) {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    private val mutableView = MutableStateFlow(WatchlistView.ALL)
    val view: StateFlow<WatchlistView> = mutableView.asStateFlow()

    val grid = TitleGrid(scope) { repository.page(it) }
    private val scrolls = WatchlistView.entries.associateWith { LazyGridState() }
    val scroll: LazyGridState get() = scrolls.getValue(mutableView.value)

    init {
        scope.launch {
            var listed = emptySet<Long>()
            grid.state.map { state -> state.cards.map { it.workId }.toSet() }.distinctUntilChanged().collect { ids ->
                // Only newly read titles: one the viewer just took off must not come back.
                (ids - listed).forEach { titles.noteRemembered(it, true) }
                listed = ids
            }
        }
        grid.restart()
    }

    fun show(view: WatchlistView) {
        mutableView.value = view
    }

    fun onShown() = grid.refresh()

    fun close() = scope.cancel()
}
