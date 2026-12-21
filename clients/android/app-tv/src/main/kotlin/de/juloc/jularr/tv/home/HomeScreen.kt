package de.juloc.jularr.tv.home

import androidx.compose.foundation.ExperimentalFoundationApi
import androidx.compose.foundation.background
import androidx.compose.foundation.gestures.BringIntoViewSpec
import androidx.compose.foundation.gestures.LocalBringIntoViewSpec
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyListState
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.SideEffect
import androidx.compose.runtime.State
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.snapshotFlow
import androidx.compose.runtime.withFrameNanos
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.input.key.onPreviewKeyEvent
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.tv.material3.Button
import androidx.tv.material3.MaterialTheme
import androidx.tv.material3.Text
import de.juloc.jularr.tv.R
import de.juloc.jularr.tv.TvBackdrop
import de.juloc.jularr.tv.TvCardSize
import de.juloc.jularr.tv.TvContentFilter
import de.juloc.jularr.tv.TvFilterChipRow
import de.juloc.jularr.tv.TvFocusMemory
import de.juloc.jularr.tv.TvPosterCard
import de.juloc.jularr.tv.TvUpdateHint
import de.juloc.jularr.tv.TvWideCard
import de.juloc.jularr.tv.tvString
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.flow.filterNotNull

private const val FOCUS_REST_MS = 220L
private const val FIRST_FOCUS_FRAMES = 10
private const val FOCUS_MEMORY_KEY = "home"
private const val LOAD_MORE_LEAD = 4

/** Collects Home's state for as long as it is on screen and hands the stateless [HomeScreen] what it needs. */
@Composable
internal fun HomeRoute(
    viewModel: HomeViewModel,
    serverOrigin: String,
    requestHeaders: Map<String, String>,
    focusMemory: TvFocusMemory,
    notice: String?,
    updateHint: TvUpdateHint?,
    onOpenUpdate: () -> Unit,
    onOpen: (HomeTarget) -> Unit,
) {
    val state by viewModel.state.collectAsStateWithLifecycle()
    LaunchedEffect(viewModel) { viewModel.onShown() }
    HomeScreen(
        state = state,
        serverOrigin = serverOrigin,
        requestHeaders = requestHeaders,
        focusMemory = focusMemory,
        notice = notice,
        updateHint = updateHint,
        onOpenUpdate = onOpenUpdate,
        onFilter = viewModel::setFilter,
        onLoadMore = viewModel::loadMore,
        onOpen = onOpen,
    )
}

private data class HomeSpotlight(val title: String, val imageUrl: String?, val facts: List<String>, val overview: String?)

private fun HomeCard.spotlight() = HomeSpotlight(title, backdropUrl ?: imageUrl, listOfNotNull(year?.toString()), overview)

/** Whether the viewer has pressed a key yet, and the card that takes the first focus. */
private class HomeFocus(var userMoved: Boolean) {
    val firstCard = FocusRequester()
}

/**
 * Home works like a streaming service: rows of bare posters, and the focused title fills the top of the
 * screen with its backdrop, name, a few facts and its story. Until the viewer presses a key the list stays on
 * the first card of the first row, whatever arrives later; after that, late rows never move what they look at.
 */
@OptIn(ExperimentalFoundationApi::class)
@Composable
internal fun HomeScreen(
    state: HomeUiState,
    serverOrigin: String,
    requestHeaders: Map<String, String>,
    focusMemory: TvFocusMemory,
    notice: String?,
    updateHint: TvUpdateHint?,
    onOpenUpdate: () -> Unit,
    onFilter: (TvContentFilter) -> Unit,
    onLoadMore: () -> Unit,
    onOpen: (HomeTarget) -> Unit,
) {
    val rows = state.rows
    val restoringKey = remember { focusMemory.recall(FOCUS_MEMORY_KEY) }
    val focus = remember { HomeFocus(userMoved = restoringKey != null) }
    val listState = rememberLazyListState()
    val message = notice ?: state.error?.let { homeErrorText(it) }?.takeIf { it.isNotEmpty() }
    val leadingItems = (if (message != null) 1 else 0) + (if (updateHint != null) 1 else 0)
    val restoreRow = rows.indexOfFirst { row -> row.cards.any { it.key == restoringKey } }

    val focusedSpotlight = remember { mutableStateOf<HomeSpotlight?>(null) }
    val spotlight = remember { mutableStateOf<HomeSpotlight?>(null) }
    LaunchedEffect(rows) { if (spotlight.value == null) spotlight.value = rows.firstOrNull()?.cards?.firstOrNull()?.spotlight() }
    LaunchedEffect(Unit) {
        snapshotFlow { focusedSpotlight.value }.filterNotNull().collectLatest { next ->
            delay(FOCUS_REST_MS)
            spotlight.value = next
        }
    }

    SideEffect { if (!focus.userMoved && restoreRow < 0) listState.requestScrollToItem(0) }
    LaunchedEffect(restoreRow) { if (restoreRow >= 0) listState.scrollToItem(leadingItems + restoreRow) }
    val firstKey = rows.firstOrNull()?.cards?.firstOrNull()?.key
    LaunchedEffect(firstKey) {
        if (firstKey == null || focus.userMoved) return@LaunchedEffect
        repeat(FIRST_FOCUS_FRAMES) {
            withFrameNanos { }
            if (runCatching { focus.firstCard.requestFocus() }.isSuccess) return@LaunchedEffect
        }
    }

    val onCardFocused = remember(focusMemory) {
        { card: HomeCard ->
            focusMemory.remember(FOCUS_MEMORY_KEY, card.key)
            focusedSpotlight.value = card.spotlight()
        }
    }

    Box(
        Modifier.fillMaxSize().background(MaterialTheme.colorScheme.background)
            .onPreviewKeyEvent { focus.userMoved = true; false },
    ) {
        HomeBackdrop(spotlight, serverOrigin, requestHeaders)
        Column(Modifier.fillMaxSize()) {
            Box(Modifier.padding(start = 44.dp, top = 24.dp)) {
                TvFilterChipRow(state.filter, focusMemory, FOCUS_MEMORY_KEY, onFilter)
            }
            HomeSpotlightText(spotlight, Modifier.padding(start = 48.dp, top = 8.dp, end = 48.dp).height(156.dp))
            CompositionLocalProvider(LocalBringIntoViewSpec provides rememberPinToStart(44.dp)) {
                LazyColumn(
                    state = listState,
                    modifier = Modifier.weight(1f).fillMaxWidth(),
                    contentPadding = PaddingValues(start = 34.dp, top = 20.dp, bottom = 120.dp),
                    verticalArrangement = Arrangement.spacedBy(4.dp),
                ) {
                    message?.let { text ->
                        item(key = "error", contentType = "message") { Text(text, color = MaterialTheme.colorScheme.error) }
                    }
                    updateHint?.let { hint ->
                        item(key = "update-hint", contentType = "button") {
                            Button(onClick = onOpenUpdate, modifier = Modifier.padding(start = 10.dp, bottom = 8.dp)) {
                                Text(when (hint) {
                                    is TvUpdateHint.Required -> tvString(R.string.tv_update_hint_required)
                                    is TvUpdateHint.Available -> tvString(R.string.tv_update_hint_available, hint.version)
                                })
                            }
                        }
                    }
                    itemsIndexed(rows, key = { _, row -> row.key }, contentType = { _, row -> row.style }) { index, row ->
                        HomeCardRow(
                            row = row,
                            restoringKey = restoringKey.takeIf { index == restoreRow },
                            firstCard = focus.firstCard.takeIf { index == 0 },
                            serverOrigin = serverOrigin,
                            requestHeaders = requestHeaders,
                            onLoadMore = onLoadMore.takeIf { row.paged && state.canLoadMore },
                            onFocused = onCardFocused,
                            onOpen = onOpen,
                        )
                    }
                    if (rows.isEmpty() && !state.loading) item(key = "empty", contentType = "message") {
                        Text(
                            tvString(if (state.libraryEmpty) R.string.tv_home_empty else R.string.tv_home_no_media_of_type),
                            style = MaterialTheme.typography.bodyLarge,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                    }
                }
            }
        }
    }
}

@OptIn(ExperimentalFoundationApi::class)
@Composable
private fun HomeCardRow(
    row: HomeRow,
    restoringKey: String?,
    firstCard: FocusRequester?,
    serverOrigin: String,
    requestHeaders: Map<String, String>,
    onLoadMore: (() -> Unit)?,
    onFocused: (HomeCard) -> Unit,
    onOpen: (HomeTarget) -> Unit,
) {
    val rowState = rememberLazyListState()
    val restoreIndex = row.cards.indexOfFirst { it.key == restoringKey }
    LaunchedEffect(restoreIndex) { if (restoreIndex >= 0) rowState.scrollToItem(restoreIndex) }
    LoadMoreNearEnd(rowState, row.cards.size, onLoadMore)
    Column(verticalArrangement = Arrangement.spacedBy(2.dp)) {
        Text(
            homeTitleText(row.title),
            style = MaterialTheme.typography.titleMedium,
            color = MaterialTheme.colorScheme.onSurface,
            modifier = Modifier.padding(start = 14.dp),
        )
        CompositionLocalProvider(LocalBringIntoViewSpec provides rememberPinToStart(14.dp)) {
            LazyRow(
                state = rowState,
                horizontalArrangement = Arrangement.spacedBy(TvCardSize.RowSpacing),
                contentPadding = RowPadding,
            ) {
                itemsIndexed(row.cards, key = { _, card -> card.key }, contentType = { _, _ -> row.style }) { index, card ->
                    val requester = remember(card.key, firstCard != null && index == 0) {
                        if (firstCard != null && index == 0) firstCard else FocusRequester()
                    }
                    LaunchedEffect(card.key, restoringKey) {
                        if (card.key == restoringKey) runCatching { requester.requestFocus() }
                    }
                    val open = remember(card, onOpen) { { onOpen(card.target) } }
                    val focused = remember(card, onFocused) { { onFocused(card) } }
                    if (row.style == HomeRowStyle.WIDE) {
                        TvWideCard(card.title, card.imageUrl, serverOrigin, requestHeaders, open,
                            progress = card.progress, focusRequester = requester, onFocused = focused)
                    } else {
                        TvPosterCard(card.title, card.imageUrl, serverOrigin, requestHeaders, open,
                            focusRequester = requester, onFocused = focused)
                    }
                }
            }
        }
    }
}

/** Asks for the next page while a few cards are still ahead, so the end of a row is never a wall. */
@Composable
private fun LoadMoreNearEnd(state: LazyListState, count: Int, onLoadMore: (() -> Unit)?) {
    val load by rememberUpdatedState(onLoadMore)
    LaunchedEffect(state, count) {
        snapshotFlow { (state.layoutInfo.visibleItemsInfo.lastOrNull()?.index ?: 0) >= count - LOAD_MORE_LEAD }
            .distinctUntilChanged()
            .collect { nearEnd -> if (nearEnd && count > 0) load?.invoke() }
    }
}

@Composable
private fun HomeBackdrop(spotlight: State<HomeSpotlight?>, serverOrigin: String, requestHeaders: Map<String, String>) {
    TvBackdrop(spotlight.value?.imageUrl, serverOrigin, requestHeaders)
}

@Composable
private fun HomeSpotlightText(spotlightState: State<HomeSpotlight?>, modifier: Modifier) {
    Column(modifier.fillMaxWidth(0.5f), verticalArrangement = Arrangement.spacedBy(10.dp, Alignment.Bottom)) {
        val spotlight = spotlightState.value ?: return@Column
        Text(
            spotlight.title,
            style = MaterialTheme.typography.displaySmall,
            color = MaterialTheme.colorScheme.onSurface,
            maxLines = 2,
            overflow = TextOverflow.Ellipsis,
        )
        if (spotlight.facts.isNotEmpty()) {
            Row(horizontalArrangement = Arrangement.spacedBy(18.dp)) {
                spotlight.facts.forEach { fact ->
                    Text(fact, style = MaterialTheme.typography.titleSmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                }
            }
        }
        spotlight.overview?.takeIf { it.isNotBlank() }?.let { overview ->
            Text(
                overview,
                style = MaterialTheme.typography.bodyMedium,
                color = MaterialTheme.colorScheme.onSurface.copy(alpha = 0.82f),
                maxLines = 3,
                overflow = TextOverflow.Ellipsis,
            )
        }
    }
}

/**
 * Keeps the focused row (and card) at the same place near the start of its list, like streaming apps,
 * instead of scrolling only as far as the nearest edge. [lead] leaves room for the row title or the grown card.
 */
@OptIn(ExperimentalFoundationApi::class)
@Composable
private fun rememberPinToStart(lead: Dp): BringIntoViewSpec {
    val px = with(LocalDensity.current) { lead.toPx() }
    return remember(px) {
        object : BringIntoViewSpec {
            override fun calculateScrollDistance(offset: Float, size: Float, containerSize: Float): Float = offset - px
        }
    }
}

/** Room around a card row for the focused card's growth and glow. */
private val RowPadding = PaddingValues(vertical = 14.dp, horizontal = 14.dp)
