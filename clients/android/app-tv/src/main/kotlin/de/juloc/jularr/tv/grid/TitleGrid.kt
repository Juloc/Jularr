package de.juloc.jularr.tv.grid

import androidx.activity.compose.BackHandler
import androidx.compose.foundation.ExperimentalFoundationApi
import androidx.compose.foundation.gestures.BringIntoViewSpec
import androidx.compose.foundation.gestures.LocalBringIntoViewSpec
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.RowScope
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxScope
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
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
import androidx.compose.ui.Alignment
import androidx.compose.ui.ExperimentalComposeUiApi
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.focus.FocusDirection
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.focus.onFocusChanged
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.input.key.onPreviewKeyEvent
import androidx.compose.ui.layout.onGloballyPositioned
import androidx.compose.ui.layout.positionInRoot
import androidx.compose.ui.text.style.TextAlign
import androidx.tv.material3.MaterialTheme
import androidx.tv.material3.Text
import de.juloc.jularr.tv.R
import de.juloc.jularr.tv.TvCardSize
import de.juloc.jularr.tv.TvFocusMemory
import de.juloc.jularr.tv.TvGridLoadMoreNearEnd
import de.juloc.jularr.tv.TvLoadingCircle
import de.juloc.jularr.tv.TvPill
import de.juloc.jularr.tv.TvPillKind
import de.juloc.jularr.tv.TvPosterCard
import de.juloc.jularr.tv.home.HomeCard
import de.juloc.jularr.tv.home.HomeCardMenu
import de.juloc.jularr.tv.home.HomeDimens
import de.juloc.jularr.tv.home.HomeMenuRequest
import de.juloc.jularr.tv.home.HomeTarget
import de.juloc.jularr.tv.home.rememberHomeMenu
import de.juloc.jularr.tv.home.workId
import de.juloc.jularr.tv.search.SearchDimens
import de.juloc.jularr.tv.tvString
import kotlinx.coroutines.launch

private const val FOCUS_FRAMES = 20
private const val CARD = "card"
/** A poster is 2:3. */
private const val POSTER_HEIGHT = 1.5f

/** What a list page hands to [TitleGrid]: its cards (already narrowed to the chosen view) and the state around them. */
internal class TitleGridContent(
    /** Names the page in the focus memory and in the card menu. */
    val key: String,
    val cards: List<HomeCard>,
    val remembered: Map<Long, Boolean>,
    val canRemember: Boolean,
    val loading: Boolean,
    val loaded: Boolean,
    val error: GridError?,
    val canLoadMore: Boolean,
    val emptyText: String,
    val unreachableText: String,
)

/**
 * A header (pills) on top and a grid of posters below, with the states and the hold menu of Search. The remote lands on the first
 * card, or on the card it left when the viewer comes back; BACK goes to the first card before it leaves the page.
 */
@OptIn(ExperimentalComposeUiApi::class, ExperimentalFoundationApi::class)
@Composable
internal fun TitleGrid(
    content: TitleGridContent,
    serverOrigin: String,
    requestHeaders: Map<String, String>,
    focusMemory: TvFocusMemory,
    onOpen: (HomeTarget) -> Unit,
    onPlay: (Long) -> Unit,
    onToggleRemembered: (Long) -> Unit,
    onLoadMore: () -> Unit,
    onRetry: () -> Unit,
    header: @Composable () -> Unit,
    /** Drawn over the page, given where the page begins on the screen (a pill's menu). */
    overlay: @Composable BoxScope.(Offset) -> Unit = {},
    /** The card menu offers to load a missing title, on the pages that pass [onLoad]. */
    canRequest: Boolean = false,
    onLoad: (workId: Long, andPlay: Boolean) -> Unit = { _, _ -> },
) {
    val cards = content.cards
    val scope = rememberCoroutineScope()
    val gridState = rememberLazyGridState()
    val first = remember { FocusRequester() }
    val target = remember { FocusRequester() }
    var targetIndex by remember { mutableIntStateOf(-1) }
    var focusedIndex by remember { mutableIntStateOf(0) }
    var inGrid by remember { mutableStateOf(false) }
    var touched by remember { mutableStateOf(false) }
    var claimed by remember { mutableStateOf(false) }
    var leaving by remember { mutableStateOf<String?>(null) }
    var origin by remember { mutableStateOf(Offset.Zero) }

    suspend fun focusCard(index: Int) {
        if (index < 0) return
        gridState.scrollToItem(index)
        targetIndex = index
        repeat(FOCUS_FRAMES) {
            withFrameNanos { }
            val requester = if (index == 0) first else target
            if (runCatching { requester.requestFocus(FocusDirection.Enter) }.getOrDefault(false)) return
        }
    }

    // Once per visit, when the first cards are there; a viewer who already moved keeps their place.
    LaunchedEffect(cards.isNotEmpty()) {
        if (claimed || touched || cards.isEmpty()) return@LaunchedEffect
        claimed = true
        focusCard(GridLogic.focusIndex(cards.map { it.key }, focusMemory.recall(content.key)))
    }
    // The card whose menu forgot it is gone: the remote goes to the one that moved into its place.
    LaunchedEffect(cards) {
        val gone = leaving ?: return@LaunchedEffect
        if (cards.any { it.key == gone }) return@LaunchedEffect
        leaving = null
        focusCard(GridLogic.focusIndex(cards.map { it.key }, null, focusedIndex))
    }
    // A narrowed view may show few of the loaded titles: read on until the screen has something to scroll.
    LaunchedEffect(cards.size, content.canLoadMore, content.loading) {
        if (content.canLoadMore && !content.loading && cards.size < SearchDimens.LoadMoreLead) onLoadMore()
    }
    TvGridLoadMoreNearEnd(gridState, onLoadMore.takeIf { content.canLoadMore }, SearchDimens.LoadMoreLead)
    BackHandler(enabled = inGrid && focusedIndex > 0) { scope.launch { focusCard(0) } }

    val menu = rememberHomeMenu(onOpen, onPlay, onToggleRemembered, {}, {}, onLoad)
    val heldKey = menu.current?.card?.key

    Box(
        Modifier.fillMaxSize().background(MaterialTheme.colorScheme.background)
            .onPreviewKeyEvent { touched = true; false }
            .onGloballyPositioned {
                origin = it.positionInRoot()
                menu.pageOrigin = origin
            },
    ) {
        Column(Modifier.fillMaxSize().padding(start = SearchDimens.Start)) {
            header()
            BoxWithConstraints(Modifier.weight(1f).fillMaxSize()) {
                // Room under the last row, so it too can stand at the top of the grid.
                val lastRowRoom = (maxHeight - SearchDimens.GridTop - SearchDimens.CardWidth * POSTER_HEIGHT - TvCardSize.PosterCaptionHeight)
                    .coerceAtLeast(SearchDimens.GridBottom)
                val rowTop = with(LocalDensity.current) { SearchDimens.GridTop.toPx() }
                // The row the remote is in stands where the first row stood: no half row is left under the pills.
                val rowAtTop = remember(rowTop) {
                    object : BringIntoViewSpec {
                        override fun calculateScrollDistance(offset: Float, size: Float, containerSize: Float): Float = offset - rowTop
                    }
                }
                if (cards.isNotEmpty()) CompositionLocalProvider(LocalBringIntoViewSpec provides rowAtTop) {
                    LazyVerticalGrid(
                        columns = GridCells.FixedSize(SearchDimens.CardWidth),
                        state = gridState,
                        modifier = Modifier.fillMaxSize().alpha(if (content.loading) SearchDimens.DimmedAlpha else 1f)
                            .onFocusChanged { inGrid = it.hasFocus },
                        contentPadding = PaddingValues(top = SearchDimens.GridTop, end = SearchDimens.GridEnd, bottom = lastRowRoom),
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
                                focusRequester = when (index) {
                                    0 -> first
                                    targetIndex -> target
                                    else -> null
                                },
                                onFocused = {
                                    focusMemory.remember(content.key, card.key)
                                    focusedIndex = index
                                },
                                width = SearchDimens.CardWidth,
                                caption = card.title,
                                mark = card.mark,
                                onLongPress = { bounds, back -> menu.open(HomeMenuRequest(card, content.key, bounds, back)) },
                                held = heldKey == card.key,
                            )
                        }
                    }
                }
                GridStates(content, onRetry, first)
            }
        }
        overlay(origin)
        menu.current?.let { request ->
            val workId = request.card.target.workId()
            val remembered = workId?.let { content.remembered[it] }
            val actions = menu.actions
            HomeCardMenu(
                request,
                remembered,
                content.canRemember,
                actions.copy(onRemember = { card ->
                    // Forgetting a title takes it off the Favorites page, so its menu closes with it.
                    if (content.key == FAVORITES_PAGE && remembered == true) {
                        leaving = card.key
                        menu.current = null
                    }
                    actions.onRemember(card)
                }),
                canRequest,
            )
        }
    }
}

/** A list page's heading over its pills. */
@Composable
internal fun GridHeader(title: String, pills: @Composable RowScope.() -> Unit) {
    Column(Modifier.padding(top = GridDimens.TitleTop)) {
        Text(
            title,
            style = MaterialTheme.typography.headlineSmall,
            fontSize = GridDimens.TitleSize,
            fontWeight = FontWeight.SemiBold,
            color = MaterialTheme.colorScheme.onSurface,
        )
        Row(
            Modifier.padding(top = SearchDimens.PillsTop),
            horizontalArrangement = Arrangement.spacedBy(HomeDimens.ChipGap),
            verticalAlignment = Alignment.CenterVertically,
            content = pills,
        )
    }
}

/** The focus memory and menu key of the Favorites page; its menu says Remove where others say Remembered. */
internal const val FAVORITES_PAGE = "favorites"

/** What stands in the place of the grid while it has nothing to show. */
@Composable
private fun BoxScope.GridStates(content: TitleGridContent, onRetry: () -> Unit, start: FocusRequester) {
    if (content.cards.isNotEmpty()) return
    val scheme = MaterialTheme.colorScheme
    val (text, retry) = when {
        content.error == GridError.Unreachable -> content.unreachableText to true
        content.error == GridError.NotAllowed -> tvString(R.string.tv_home_error_not_allowed) to false
        content.loading || !content.loaded || content.canLoadMore -> {
            Box(Modifier.align(Alignment.Center)) { TvLoadingCircle(scheme.onSurfaceVariant) }
            return
        }
        else -> content.emptyText to false
    }
    Column(
        Modifier.align(Alignment.Center).width(SearchDimens.MessageWidth),
        horizontalAlignment = Alignment.CenterHorizontally,
        verticalArrangement = Arrangement.spacedBy(SearchDimens.MessageGap),
    ) {
        Text(text, style = MaterialTheme.typography.bodyLarge, color = scheme.onSurfaceVariant, textAlign = TextAlign.Center, modifier = Modifier.fillMaxWidth())
        if (retry) TvPill(tvString(R.string.tv_home_retry), onRetry, Modifier.focusRequester(start), TvPillKind.Button)
    }
}
