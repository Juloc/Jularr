package de.juloc.jularr.phone.search

import androidx.compose.runtime.Composable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import de.juloc.jularr.core.app.home.requestCard
import de.juloc.jularr.core.app.home.withRequest
import de.juloc.jularr.phone.grid.WatchOnScreen
import de.juloc.jularr.phone.grid.rememberCardActions
import de.juloc.jularr.phone.session.CurrentAccount

/** [focus] is true once after the viewer tapped the search tab a second time. */
@Composable
internal fun SearchRoute(account: CurrentAccount, focus: Boolean, onFocused: () -> Unit) {
    val model = remember(account) { account.pages.search() }
    val ui by model.state.collectAsState()
    val grid by model.grid.state.collectAsState()
    val recent by model.recent.collectAsState()
    val requests by model.requests.state.collectAsState()
    WatchOnScreen(model, model.requests, model::onShown)
    val cards = remember(grid.cards, requests.titles) {
        val requested = requests.titles.map(::requestCard)
        grid.cards.map { it.withRequest(requested) }
    }
    SearchScreen(
        model.text, ui, grid.copy(cards = cards), recent, model.gridScroll, model.listScroll,
        rememberCardActions(account.titles, model::remember), focus, onFocused,
        SearchCallbacks(model::type, model::submit, model::filter, model.grid::loadMore, model.grid::retry),
    )
}
