package de.juloc.jularr.tv.favorites

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.padding
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import de.juloc.jularr.tv.R
import de.juloc.jularr.tv.TvFocusMemory
import de.juloc.jularr.tv.TvPillTab
import de.juloc.jularr.tv.grid.FAVORITES_PAGE
import de.juloc.jularr.tv.grid.GridViewModel
import de.juloc.jularr.tv.grid.TitleGrid
import de.juloc.jularr.tv.grid.TitleGridContent
import de.juloc.jularr.tv.home.HomeDimens
import de.juloc.jularr.tv.home.HomeTarget
import de.juloc.jularr.tv.tvString

private const val VIEW_KEY = "favorites-view"

/** Everything remembered; the pills show all of it, what is here or what is still missing. */
@Composable
internal fun FavoritesRoute(
    viewModel: GridViewModel<Unit>,
    serverOrigin: String,
    requestHeaders: Map<String, String>,
    focusMemory: TvFocusMemory,
    onOpen: (HomeTarget) -> Unit,
    onPlay: (Long) -> Unit,
    onUnauthorized: () -> Unit,
) {
    val state by viewModel.state.collectAsStateWithLifecycle()
    LaunchedEffect(viewModel) { viewModel.onShown() }
    LaunchedEffect(viewModel) { viewModel.unauthorized.collect { onUnauthorized() } }
    var view by remember {
        mutableStateOf(FavoritesView.entries.firstOrNull { it.name == focusMemory.recall(VIEW_KEY) } ?: FavoritesView.ALL)
    }
    TitleGrid(
        content = TitleGridContent(
            key = FAVORITES_PAGE,
            cards = remember(state.cards, view) { FavoritesLogic.visible(state.cards, view) },
            remembered = state.remembered,
            canRemember = state.canRemember,
            loading = state.loading,
            loaded = state.loaded,
            error = state.error,
            canLoadMore = state.canLoadMore,
            emptyText = tvString(if (state.cards.isEmpty()) R.string.tv_favorites_empty else R.string.tv_favorites_filter_empty),
            unreachableText = tvString(R.string.tv_favorites_unreachable),
        ),
        serverOrigin = serverOrigin,
        requestHeaders = requestHeaders,
        focusMemory = focusMemory,
        onOpen = onOpen,
        onPlay = onPlay,
        onToggleRemembered = viewModel::toggleRemembered,
        onLoadMore = viewModel::loadMore,
        onRetry = viewModel::retry,
        header = {
            Row(Modifier.padding(top = HomeDimens.EdgeTop), horizontalArrangement = Arrangement.spacedBy(HomeDimens.ChipGap)) {
                FavoritesView.entries.forEach { option ->
                    val label = when (option) {
                        FavoritesView.ALL -> R.string.tv_favorites_all
                        FavoritesView.HERE -> R.string.tv_favorites_available
                        FavoritesView.MISSING -> R.string.tv_favorites_missing
                    }
                    TvPillTab(tvString(label), selected = view == option, onClick = {
                        view = option
                        focusMemory.remember(VIEW_KEY, option.name)
                    })
                }
            }
        },
    )
}
