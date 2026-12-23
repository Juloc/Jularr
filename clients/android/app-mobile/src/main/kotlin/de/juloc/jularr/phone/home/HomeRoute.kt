package de.juloc.jularr.phone.home

import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.LocalLifecycleOwner
import androidx.lifecycle.repeatOnLifecycle
import de.juloc.jularr.core.app.home.HomeTarget
import de.juloc.jularr.phone.session.CurrentAccount
import de.juloc.jularr.phone.session.MenuTitle
import de.juloc.jularr.phone.ui.SeeCovers

/** Connects the Home screen with the account: its state, the title actions and the refresh on return to the front. */
@Composable
internal fun HomeRoute(account: CurrentAccount, letter: String, onAccount: () -> Unit, onSearch: () -> Unit) {
    val model = remember(account) { account.pages.home() }
    val titles = account.titles
    val state by model.state.collectAsState()
    val remembered by titles.remembered.collectAsState()
    val owner = LocalLifecycleOwner.current
    LaunchedEffect(model, owner) {
        owner.lifecycle.repeatOnLifecycle(Lifecycle.State.STARTED) {
            model.onShown()
            model.requests.watch()
        }
    }
    val callbacks = remember(model, titles, onAccount, onSearch) {
        HomeCallbacks(
            onFilter = model::setFilter,
            onAccount = onAccount,
            onSearch = onSearch,
            onRetry = model::retry,
            onRefresh = {
                model.refresh()
                account.covers.refresh()
            },
            onMore = model::loadMore,
            onPlay = { titles.play(it.workId, (it.target as? HomeTarget.Resume)?.mediaAssetId) },
            onDetails = { titles.openDetails(it.workId) },
            onMenu = { card, rowKey, subtitle ->
                val asset = (card.target as? HomeTarget.Resume)?.mediaAssetId
                titles.openMenu(
                    MenuTitle(
                        card.workId, card.title, subtitle, card.backdropUrl.takeIf { asset != null } ?: card.imageUrl,
                        wide = asset != null, playable = card.inLibrary, assetId = asset,
                        onRemove = if (rowKey == "continue") ({ model.hideContinue(card.workId) }) else null,
                    ),
                )
            },
            onRemember = { titles.toggleRemembered(it.workId) },
            onHeroShown = { titles.loadRemembered(it.workId) },
        )
    }
    SeeCovers(remember(state.rows) { state.rows.flatMap { row -> row.cards.map { it.fact } } })
    HomeScreen(state, HomeAccount(letter, account.colorIndex), remembered, account.rights.canRemember, callbacks)
}
