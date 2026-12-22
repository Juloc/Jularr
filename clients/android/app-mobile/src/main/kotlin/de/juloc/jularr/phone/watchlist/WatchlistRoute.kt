package de.juloc.jularr.phone.watchlist

import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import de.juloc.jularr.core.app.home.requestCard
import de.juloc.jularr.core.app.watchlist.WatchlistView
import de.juloc.jularr.core.app.watchlist.watchlistShown
import de.juloc.jularr.phone.grid.WatchOnScreen
import de.juloc.jularr.phone.grid.rememberCardActions
import de.juloc.jularr.phone.session.CurrentAccount

/** A filtered view with fewer cards than this reads on, so it does not look empty while more may follow. */
private const val FILL = 12

@Composable
internal fun WatchlistRoute(account: CurrentAccount) {
    val model = remember(account) { account.pages.watchlist() }
    val view by model.view.collectAsState()
    val grid by model.grid.state.collectAsState()
    val requests by model.requests.state.collectAsState()
    val remembered by account.titles.remembered.collectAsState()
    WatchOnScreen(model, model.requests, model::onShown)
    val shown = remember(view, grid.cards, requests.titles, remembered) {
        watchlistShown(view, grid.cards, requests.titles.map(::requestCard), remembered)
    }
    LaunchedEffect(view, shown.size, grid.hasMore, grid.loadingMore) {
        if (view != WatchlistView.REQUESTED && shown.size < FILL && grid.error == null) model.grid.loadMore()
    }
    val state = if (view == WatchlistView.REQUESTED) {
        grid.copy(cards = shown, loading = false, loadingMore = false, error = null, hasMore = false)
    } else {
        grid.copy(cards = shown, loading = grid.loading || (shown.isEmpty() && grid.hasMore && grid.error == null))
    }
    WatchlistScreen(
        view, state, model.scroll, rememberCardActions(account.titles),
        onView = model::show, onMore = model.grid::loadMore, onRetry = model.grid::retry,
    )
}
