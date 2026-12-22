package de.juloc.jularr.tv.search

import androidx.activity.compose.BackHandler
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.grid.GridCells
import androidx.compose.foundation.lazy.grid.LazyVerticalGrid
import androidx.compose.foundation.lazy.grid.itemsIndexed
import androidx.compose.foundation.lazy.grid.rememberLazyGridState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.runtime.withFrameNanos
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.focus.FocusDirection
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.focus.onFocusChanged
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.layout.onGloballyPositioned
import androidx.compose.ui.layout.positionInRoot
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.tv.material3.MaterialTheme
import androidx.tv.material3.Text
import de.juloc.jularr.tv.R
import de.juloc.jularr.tv.TvContentFilter
import de.juloc.jularr.tv.TvFocusMemory
import de.juloc.jularr.tv.TvGridLoadMoreNearEnd
import de.juloc.jularr.tv.TvPosterCard
import de.juloc.jularr.tv.home.HomeCardMenu
import de.juloc.jularr.tv.home.HomeDimens
import de.juloc.jularr.tv.home.HomeMenuRequest
import de.juloc.jularr.tv.home.HomeTarget
import de.juloc.jularr.tv.home.rememberHomeMenu
import de.juloc.jularr.tv.home.workId
import de.juloc.jularr.tv.tvString
import kotlinx.coroutines.launch

private const val FOCUS_MEMORY_KEY = "search"
private const val FIELD_START_FRAMES = 10
private const val HIT_FRAMES = 40
private const val HIT_KEPT_FRAMES = 3

/** Collects Search's state for as long as it is on screen and hands the stateless [SearchScreen] what it needs. */
@Composable
internal fun SearchRoute(
    viewModel: SearchViewModel,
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
    SearchScreen(
        state = state,
        serverOrigin = serverOrigin,
        requestHeaders = requestHeaders,
        focusMemory = focusMemory,
        actions = remember(viewModel) {
            SearchActions(
                onQuery = viewModel::setQuery, onSubmit = viewModel::submit, onType = viewModel::setType, onGenre = viewModel::setGenre,
                onYear = viewModel::setYear, onCountry = viewModel::setCountry, onSort = viewModel::setSort, onReset = viewModel::reset,
                onRetry = viewModel::retry, onLoadMore = viewModel::loadMore, onRemember = viewModel::toggleRemembered,
                onKnowRemembered = viewModel::loadRemembered,
            )
        },
        onOpen = onOpen,
        onPlay = onPlay,
    )
}

internal class SearchActions(
    val onQuery: (String) -> Unit,
    val onSubmit: () -> Unit,
    val onType: (TvContentFilter) -> Unit,
    val onGenre: (Int?) -> Unit,
    val onYear: (Int?) -> Unit,
    val onCountry: (String?) -> Unit,
    val onSort: (Int?) -> Unit,
    val onReset: () -> Unit,
    val onRetry: () -> Unit,
    val onLoadMore: () -> Unit,
    val onRemember: (Long) -> Unit,
    val onKnowRemembered: (Long) -> Unit,
)

/**
 * The field on top, the pills under it, a grid of posters below. The remote starts on the field; coming back from a title it
 * lands on the poster it left, with the same results.
 */
@Composable
internal fun SearchScreen(
    state: SearchUiState,
    serverOrigin: String,
    requestHeaders: Map<String, String>,
    focusMemory: TvFocusMemory,
    actions: SearchActions,
    onOpen: (HomeTarget) -> Unit,
    onPlay: (Long) -> Unit,
) {
    val cards = state.cards
    val scope = rememberCoroutineScope()
    val gridState = rememberLazyGridState()
    val pills = remember { SearchPillFocus() }
    val fieldFocus = remember { FocusRequester() }
    val firstCard = remember { FocusRequester() }
    val restoreCard = remember { FocusRequester() }
    val restoring = remember { focusMemory.recall(FOCUS_MEMORY_KEY)?.takeIf { key -> cards.any { it.key == key } } }
    val restoreIndex = if (restoring == null) -1 else cards.indexOfFirst { it.key == restoring }
    val restoreRequester = if (restoreIndex <= 0) firstCard else restoreCard
    var openMenu by remember { mutableStateOf<SearchMenuKind?>(null) }
    var origin by remember { mutableStateOf(Offset.Zero) }
    var inGrid by remember { mutableStateOf(false) }
    var focusedIndex by remember { mutableIntStateOf(0) }
    var goToFirstHit by remember { mutableStateOf(false) }

    LaunchedEffect(Unit) {
        if (restoreIndex >= 0) {
            gridState.scrollToItem(restoreIndex)
            withFrameNanos { }
            runCatching { restoreRequester.requestFocus() }
        } else {
            repeat(FIELD_START_FRAMES) {
                withFrameNanos { }
                if (runCatching { fieldFocus.requestFocus() }.isSuccess) return@LaunchedEffect
            }
        }
    }
    // The keyboard's search key waits for the answer to what was typed, then the remote goes to the first hit (or back to the field).
    suspend fun focusFirstHit() {
        // The closing keyboard can hand the remote back to the field after the card took it, so the card is asked again until it keeps it.
        if (cards.isEmpty()) {
            repeat(FIELD_START_FRAMES) {
                withFrameNanos { }
                if (runCatching { fieldFocus.requestFocus(FocusDirection.Enter) }.getOrDefault(false)) return
            }
            return
        }
        var kept = 0
        repeat(HIT_FRAMES) {
            withFrameNanos { }
            if (inGrid) kept++ else { kept = 0; runCatching { firstCard.requestFocus(FocusDirection.Enter) } }
            if (kept >= HIT_KEPT_FRAMES) return
        }
    }
    LaunchedEffect(goToFirstHit, state.loading, cards.isEmpty()) {
        if (!goToFirstHit || state.loading) return@LaunchedEffect
        // Cleared only at the end: clearing it first would restart this effect and cancel the move.
        try {
            gridState.scrollToItem(0)
            // The keyboard closes and the field takes the remote first; the card can take it a frame or two later.
            focusFirstHit()
        } finally {
            goToFirstHit = false
        }
    }
    BackHandler(enabled = inGrid && focusedIndex > 0) {
        scope.launch {
            gridState.scrollToItem(0)
            withFrameNanos { }
            runCatching { firstCard.requestFocus() }
        }
    }
    TvGridLoadMoreNearEnd(gridState, actions.onLoadMore.takeIf { state.canLoadMore }, SearchDimens.LoadMoreLead)

    val menu = rememberHomeMenu(onOpen, onPlay, actions.onRemember, actions.onKnowRemembered, {})
    val heldKey = menu.current?.card?.key
    fun closeMenu() {
        val kind = openMenu ?: return
        openMenu = null
        scope.launch {
            withFrameNanos { }
            runCatching { pills.menus.getValue(kind).requestFocus() }
        }
    }

    Box(
        Modifier.fillMaxSize().background(MaterialTheme.colorScheme.background)
            .onGloballyPositioned {
                origin = it.positionInRoot()
                menu.pageOrigin = origin
            },
    ) {
        Column(Modifier.fillMaxSize().padding(start = SearchDimens.Start, top = SearchDimens.Top)) {
            SearchField(
                query = state.query,
                onQueryChange = actions.onQuery,
                focus = fieldFocus,
                down = pills.types.getValue(state.filters.type),
                onSearch = { actions.onSubmit(); goToFirstHit = true },
                onFocused = { focusMemory.remember(FOCUS_MEMORY_KEY, FIELD) },
            )
            SearchPills(state, pills, onType = actions.onType, onMenu = { openMenu = it })
            if (state.onlyOwn && cards.isNotEmpty()) {
                Text(
                    tvString(R.string.tv_search_only_own),
                    style = MaterialTheme.typography.bodyMedium,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                    modifier = Modifier.padding(start = SearchDimens.NoteStart, top = SearchDimens.NoteTop),
                )
            }
            Box(Modifier.weight(1f).fillMaxSize()) {
                if (cards.isNotEmpty()) {
                    LazyVerticalGrid(
                        columns = GridCells.FixedSize(SearchDimens.CardWidth),
                        state = gridState,
                        modifier = Modifier.fillMaxSize().alpha(if (state.loading) SearchDimens.DimmedAlpha else 1f)
                            .onFocusChanged { inGrid = it.hasFocus },
                        contentPadding = PaddingValues(top = SearchDimens.GridTop, end = SearchDimens.GridEnd, bottom = SearchDimens.GridBottom),
                        horizontalArrangement = Arrangement.spacedBy(SearchDimens.CardGap),
                        verticalArrangement = Arrangement.spacedBy(SearchDimens.RowGap),
                    ) {
                        itemsIndexed(cards, key = { _, card -> card.key }, contentType = { _, _ -> CARD }) { index, card ->
                            TvPosterCard(
                                title = card.title,
                                imageUrl = card.imageUrl,
                                serverOrigin = serverOrigin,
                                requestHeaders = requestHeaders,
                                onClick = { onOpen(card.target) },
                                focusRequester = when {
                                    index == 0 -> firstCard
                                    index == restoreIndex -> restoreCard
                                    else -> null
                                },
                                onFocused = {
                                    focusMemory.remember(FOCUS_MEMORY_KEY, card.key)
                                    focusedIndex = index
                                },
                                width = SearchDimens.CardWidth,
                                caption = card.title,
                                mark = card.mark,
                                onLongPress = { bounds, back -> menu.open(HomeMenuRequest(card, FOCUS_MEMORY_KEY, bounds, back)) },
                                held = heldKey == card.key,
                            )
                        }
                    }
                }
                SearchStates(state, actions, firstCard)
            }
        }
        openMenu?.let { kind ->
            val anchor = pills.boundsOf(kind)?.translate(-origin)
            if (anchor != null) SearchPillMenu(anchor, menuChoices(kind, state, actions, ::closeMenu), ::closeMenu)
        }
        menu.current?.let { request ->
            HomeCardMenu(request, request.card.target.workId()?.let { state.remembered[it] }, state.canRemember, menu.actions)
        }
    }
}

private const val CARD = "card"
private const val FIELD = "field"
