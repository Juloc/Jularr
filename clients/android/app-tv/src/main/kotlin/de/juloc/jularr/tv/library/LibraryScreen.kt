package de.juloc.jularr.tv.library

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.padding
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.KeyboardArrowDown
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.runtime.withFrameNanos
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.geometry.Rect
import androidx.compose.ui.layout.boundsInRoot
import androidx.compose.ui.layout.onGloballyPositioned
import androidx.compose.ui.text.font.FontWeight
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.tv.material3.MaterialTheme
import androidx.tv.material3.Text
import de.juloc.jularr.tv.R
import de.juloc.jularr.tv.TvContentFilter
import de.juloc.jularr.tv.TvFocusMemory
import de.juloc.jularr.tv.TvPillTab
import de.juloc.jularr.tv.grid.GridDimens
import de.juloc.jularr.tv.grid.GridUiState
import de.juloc.jularr.tv.grid.GridViewModel
import de.juloc.jularr.tv.grid.TitleGrid
import de.juloc.jularr.tv.grid.TitleGridContent
import de.juloc.jularr.tv.home.HomeDimens
import de.juloc.jularr.tv.home.HomeTarget
import de.juloc.jularr.tv.search.SearchChoice
import de.juloc.jularr.tv.search.SearchDimens
import de.juloc.jularr.tv.search.SearchPillMenu
import de.juloc.jularr.tv.tvString
import kotlinx.coroutines.launch

private const val PAGE = "library"
private val Types = listOf(TvContentFilter.MOVIES, TvContentFilter.SERIES, TvContentFilter.ANIME)

private enum class LibraryMenu { GENRE, SORT, SEEN }

/** The Library: only what the server has, narrowed by type, genre and watched, in a chosen order. */
@Composable
internal fun LibraryRoute(
    viewModel: GridViewModel<LibraryFilter>,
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
    LibraryScreen(state, viewModel, serverOrigin, requestHeaders, focusMemory, onOpen, onPlay)
}

@Composable
private fun LibraryScreen(
    state: GridUiState<LibraryFilter>,
    viewModel: GridViewModel<LibraryFilter>,
    serverOrigin: String,
    requestHeaders: Map<String, String>,
    focusMemory: TvFocusMemory,
    onOpen: (HomeTarget) -> Unit,
    onPlay: (Long) -> Unit,
) {
    val scope = rememberCoroutineScope()
    val filter = state.filter
    var openMenu by remember { mutableStateOf<LibraryMenu?>(null) }
    val pills = remember { LibraryMenu.entries.associateWith { FocusRequester() } }
    val bounds = remember { mutableMapOf<LibraryMenu, Rect>() }
    fun closeMenu() {
        val kind = openMenu ?: return
        openMenu = null
        scope.launch {
            withFrameNanos { }
            runCatching { pills.getValue(kind).requestFocus() }
        }
    }

    @Composable
    fun MenuPill(kind: LibraryMenu, text: String, active: Boolean) {
        TvPillTab(
            text,
            selected = active,
            onClick = { openMenu = kind },
            modifier = Modifier.focusRequester(pills.getValue(kind)).onGloballyPositioned { bounds[kind] = it.boundsInRoot() },
            trailingIcon = Icons.Filled.KeyboardArrowDown,
        )
    }

    TitleGrid(
        content = TitleGridContent(
            key = PAGE,
            cards = state.cards,
            remembered = state.remembered,
            canRemember = state.canRemember,
            loading = state.loading,
            loaded = state.loaded,
            error = state.error,
            canLoadMore = state.canLoadMore,
            emptyText = tvString(R.string.tv_library_empty),
            unreachableText = tvString(R.string.tv_library_unreachable),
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
            Column(Modifier.padding(top = GridDimens.TitleTop)) {
                Text(
                    tvString(R.string.tv_library_title),
                    style = MaterialTheme.typography.headlineSmall,
                    fontSize = GridDimens.TitleSize,
                    fontWeight = FontWeight.SemiBold,
                    color = MaterialTheme.colorScheme.onSurface,
                )
                Row(
                    Modifier.padding(top = SearchDimens.PillsTop),
                    horizontalArrangement = Arrangement.spacedBy(HomeDimens.ChipGap),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Types.forEach { type ->
                        TvPillTab(tvString(type.labelRes), selected = filter.type == type, onClick = { viewModel.setFilter(filter.withType(type)) })
                    }
                    if (state.options.isNotEmpty() || filter.genre != null) {
                        MenuPill(LibraryMenu.GENRE, filter.genre ?: tvString(R.string.tv_library_genre), filter.genre != null)
                    }
                    MenuPill(LibraryMenu.SORT, tvString(filter.sort.label), filter.sort != LibrarySort.ADDED)
                    MenuPill(LibraryMenu.SEEN, tvString(filter.seen.label), filter.seen != LibrarySeen.ALL)
                }
            }
        },
        overlay = { origin ->
            val kind = openMenu ?: return@TitleGrid
            val anchor = bounds[kind]?.translate(-origin) ?: return@TitleGrid
            fun choice(key: String, label: String, current: Boolean, next: LibraryFilter) =
                SearchChoice(key, label, current, onPick = { closeMenu(); viewModel.setFilter(next) })
            val choices = when (kind) {
                LibraryMenu.GENRE -> buildList {
                    add(choice("any", tvString(R.string.tv_library_any_genre), filter.genre == null, filter.copy(genre = null)))
                    state.options.forEach { add(choice("g$it", it, filter.genre == it, filter.copy(genre = it))) }
                }
                LibraryMenu.SORT -> LibrarySort.entries.map { choice(it.name, tvString(it.label), filter.sort == it, filter.copy(sort = it)) }
                LibraryMenu.SEEN -> LibrarySeen.entries.map { choice(it.name, tvString(it.label), filter.seen == it, filter.copy(seen = it)) }
            }
            SearchPillMenu(anchor, choices, ::closeMenu)
        },
    )
}

private val LibrarySort.label: Int
    get() = when (this) {
        LibrarySort.ADDED -> R.string.tv_library_sort_added
        LibrarySort.TITLE -> R.string.tv_library_sort_title
        LibrarySort.YEAR -> R.string.tv_library_sort_year
    }

private val LibrarySeen.label: Int
    get() = when (this) {
        LibrarySeen.ALL -> R.string.tv_library_seen_all
        LibrarySeen.UNSEEN -> R.string.tv_library_seen_unwatched
        LibrarySeen.SEEN -> R.string.tv_library_seen_watched
    }
