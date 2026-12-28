package de.juloc.jularr.phone.watchlist

import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.lazy.grid.LazyGridState
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import de.juloc.jularr.R
import de.juloc.jularr.core.app.grid.GridState
import de.juloc.jularr.core.app.media.LoadError
import de.juloc.jularr.core.app.watchlist.WatchlistView
import de.juloc.jularr.phone.grid.CardActions
import de.juloc.jularr.phone.grid.PillRow
import de.juloc.jularr.phone.grid.TitleGridView
import de.juloc.jularr.phone.ui.MessageState
import de.juloc.jularr.phone.ui.PhoneIcons
import de.juloc.jularr.phone.ui.Pill
import de.juloc.jularr.phone.ui.phoneString

private fun viewLabel(view: WatchlistView) = when (view) {
    WatchlistView.ALL -> R.string.mobile_filter_all
    WatchlistView.HERE -> R.string.mobile_watchlist_here
    WatchlistView.MISSING -> R.string.mobile_watchlist_missing
    WatchlistView.REQUESTED -> R.string.mobile_watchlist_requested
}

@Composable
internal fun WatchlistScreen(
    view: WatchlistView,
    grid: GridState,
    scroll: LazyGridState,
    actions: CardActions,
    onView: (WatchlistView) -> Unit,
    onMore: () -> Unit,
    onRetry: () -> Unit,
) {
    Column(Modifier.fillMaxSize().statusBarsPadding()) {
        PillRow {
            WatchlistView.entries.forEach { Pill(phoneString(viewLabel(it)), it == view, { onView(it) }) }
        }
        val error = grid.error
        when {
            grid.cards.isEmpty() && error != null -> MessageState(
                phoneString(if (error == LoadError.NotAllowed) R.string.mobile_state_not_allowed else R.string.mobile_state_offline),
                icon = PhoneIcons.Offline,
                action = phoneString(R.string.mobile_state_retry).takeIf { error != LoadError.NotAllowed },
                onAction = onRetry,
            )
            grid.cards.isEmpty() && !grid.loading -> MessageState(
                phoneString(R.string.mobile_watchlist_empty), icon = PhoneIcons.Heart,
                text = phoneString(R.string.mobile_watchlist_empty_hint),
            )
            else -> TitleGridView(grid.cards, scroll, grid.loading, grid.loadingMore, onMore, actions, heart = false)
        }
    }
}
