package de.juloc.jularr.phone.library

import androidx.compose.runtime.Composable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import de.juloc.jularr.core.app.home.requestCard
import de.juloc.jularr.core.app.home.withRequest
import de.juloc.jularr.phone.grid.WatchOnScreen
import de.juloc.jularr.phone.grid.rememberCardActions
import de.juloc.jularr.phone.session.CurrentAccount

@Composable
internal fun LibraryRoute(account: CurrentAccount) {
    val model = remember(account) { account.pages.library() }
    val query by model.query.collectAsState()
    val genres by model.genres.collectAsState()
    val grid by model.grid.state.collectAsState()
    val requests by model.requests.state.collectAsState()
    WatchOnScreen(model, model.requests, model::onShown)
    val cards = remember(grid.cards, requests.titles) {
        val requested = requests.titles.map(::requestCard)
        grid.cards.map { it.withRequest(requested) }
    }
    LibraryScreen(
        query, genres, grid.copy(cards = cards), model.scroll, rememberCardActions(account.titles),
        onChoose = model::choose, onMore = model.grid::loadMore, onRetry = model.grid::retry,
    )
}
