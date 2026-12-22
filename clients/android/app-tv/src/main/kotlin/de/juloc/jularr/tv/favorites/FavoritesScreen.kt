package de.juloc.jularr.tv.favorites

import androidx.compose.runtime.Composable
import de.juloc.jularr.tv.request.TvRequestsStore
import androidx.lifecycle.repeatOnLifecycle
import androidx.lifecycle.compose.LocalLifecycleOwner
import androidx.lifecycle.Lifecycle
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import de.juloc.jularr.tv.R
import de.juloc.jularr.tv.TvFocusMemory
import de.juloc.jularr.tv.TvPillTab
import de.juloc.jularr.tv.grid.FAVORITES_PAGE
import de.juloc.jularr.tv.grid.GridHeader
import de.juloc.jularr.tv.grid.GridViewModel
import de.juloc.jularr.tv.grid.TitleGrid
import de.juloc.jularr.tv.grid.TitleGridContent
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
    requests: TvRequestsStore,
    canRequest: Boolean,
    onLoad: (workId: Long, andPlay: Boolean) -> Unit,
) {
    val state by viewModel.state.collectAsStateWithLifecycle()
    val requested by requests.cards.collectAsStateWithLifecycle()
    val owner = LocalLifecycleOwner.current
    LaunchedEffect(requests, owner) { owner.lifecycle.repeatOnLifecycle(Lifecycle.State.STARTED) { requests.watch() } }
    LaunchedEffect(viewModel) { viewModel.onShown() }
    LaunchedEffect(viewModel) { viewModel.unauthorized.collect { onUnauthorized() } }
    var view by remember {
        mutableStateOf(FavoritesView.entries.firstOrNull { it.name == focusMemory.recall(VIEW_KEY) } ?: FavoritesView.ALL)
    }
    val showsRequests = view == FavoritesView.REQUESTED
    TitleGrid(
        content = TitleGridContent(
            key = FAVORITES_PAGE,
            cards = remember(state.cards, view, requested) { FavoritesLogic.visible(state.cards, view, requested) },
            remembered = state.remembered,
            canRemember = state.canRemember,
            // The requests are a list of their own: it has no pages and no errors to show.
            loading = !showsRequests && state.loading,
            loaded = showsRequests || state.loaded,
            error = state.error.takeUnless { showsRequests },
            canLoadMore = !showsRequests && state.canLoadMore,
            emptyText = tvString(
                when {
                    showsRequests -> R.string.tv_favorites_requested_empty
                    state.cards.isEmpty() -> R.string.tv_favorites_empty
                    else -> R.string.tv_favorites_filter_empty
                },
            ),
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
        canRequest = canRequest,
        onLoad = onLoad,
        header = {
            GridHeader(tvString(R.string.tv_favorites_title)) {
                FavoritesView.entries.forEach { option ->
                    val label = when (option) {
                        FavoritesView.ALL -> R.string.tv_favorites_all
                        FavoritesView.HERE -> R.string.tv_favorites_available
                        FavoritesView.MISSING -> R.string.tv_favorites_missing
                        FavoritesView.REQUESTED -> R.string.tv_home_row_requested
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
