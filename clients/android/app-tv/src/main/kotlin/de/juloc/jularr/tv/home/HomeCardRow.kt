package de.juloc.jularr.tv.home

import androidx.compose.foundation.ExperimentalFoundationApi
import androidx.compose.foundation.gestures.BringIntoViewSpec
import androidx.compose.foundation.gestures.LocalBringIntoViewSpec
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyListState
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.SideEffect
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.snapshotFlow
import androidx.compose.runtime.withFrameNanos
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.drawWithCache
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusProperties
import androidx.compose.ui.focus.focusRestorer
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.drawscope.Fill
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.text.TextLayoutResult
import androidx.compose.ui.text.TextMeasurer
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.drawText
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.rememberTextMeasurer
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.tv.material3.MaterialTheme
import androidx.tv.material3.Text
import de.juloc.jularr.tv.TvPosterCard
import de.juloc.jularr.tv.TvWideCard
import kotlinx.coroutines.flow.distinctUntilChanged

private const val LOAD_MORE_LEAD = 4
private const val REQUESTED_ROW = "requested"
private const val NUMBER_ALPHA = 0.55f

/**
 * One row: its title and its cards. The row remembers which card had the remote and gives it back when the remote returns;
 * every card is a keyed item of one content type, and only the two cards involved recompose when the focus moves.
 */
@OptIn(ExperimentalFoundationApi::class)
@Composable
internal fun HomeCardRow(
    row: HomeRow,
    rowItem: Int,
    restoringCard: String?,
    startFocus: FocusRequester?,
    upFocus: FocusRequester?,
    serverOrigin: String,
    requestHeaders: Map<String, String>,
    onLoadMore: (() -> Unit)?,
    onFocused: (Int, String, HomeCard) -> Unit,
    onOpen: (HomeTarget) -> Unit,
    heldKey: String?,
    onMenu: (HomeMenuRequest) -> Unit,
) {
    val firstCard = remember(startFocus) { startFocus ?: FocusRequester() }
    val rowState = rememberLazyListState()
    val restoreIndex = row.cards.indexOfFirst { it.key == restoringCard }
    val restoreRequester = remember(restoreIndex) { if (restoreIndex > 0) FocusRequester() else firstCard }
    LaunchedEffect(restoreIndex) {
        if (restoreIndex < 0) return@LaunchedEffect
        rowState.scrollToItem(restoreIndex)
        withFrameNanos { }
        runCatching { restoreRequester.requestFocus() }
    }
    // The list keeps the card in view when one comes before it. A row that stood at its start stays there, so that the title watched last is seen.
    val firstKey = row.cards.firstOrNull()?.key
    val seenFirstKey = remember { arrayOf(firstKey) }
    SideEffect {
        if (seenFirstKey[0] != firstKey && restoreIndex <= 0 && !rowState.canScrollBackward) rowState.requestScrollToItem(0)
        seenFirstKey[0] = firstKey
    }
    LoadMoreNearEnd(rowState, row.cards.size, onLoadMore)
    val measurer = rememberTextMeasurer()
    val numberStyle = remember { TextStyle(fontSize = HomeDimens.TopTenNumberSize, fontWeight = FontWeight.ExtraBold, letterSpacing = HomeDimens.TopTenNumberSpacing) }
    Column(Modifier.padding(bottom = HomeDimens.RowSpacing)) {
        Text(
            homeTitleText(row.title),
            style = MaterialTheme.typography.titleMedium,
            fontSize = HomeDimens.RowTitleSize,
            color = MaterialTheme.colorScheme.onSurface,
            modifier = Modifier.padding(start = HomeDimens.ContentStart),
        )
        CompositionLocalProvider(LocalBringIntoViewSpec provides rememberPinToStart(HomeDimens.ContentStart + if (row.style == HomeRowStyle.TOP_TEN) HomeDimens.TopTenSlot else 0.dp)) {
            LazyRow(
                state = rowState,
                modifier = Modifier
                    .focusProperties { if (upFocus != null) up = upFocus }
                    // A short row still shows its first card: while the remote returns to another one, that one is the way in.
                    .focusRestorer(if (restoreIndex > 0) restoreRequester else firstCard),
                horizontalArrangement = Arrangement.spacedBy(HomeDimens.CardGap),
                contentPadding = PaddingValues(start = HomeDimens.ContentStart, end = HomeDimens.EdgeEnd, top = HomeDimens.RowTitleGap),
            ) {
                itemsIndexed(row.cards, key = { _, card -> card.key }, contentType = { _, _ -> row.style }) { index, card ->
                    val requester = when (index) {
                        0 -> firstCard
                        restoreIndex -> restoreRequester
                        else -> null
                    }
                    when (row.style) {
                        HomeRowStyle.WIDE -> WideItem(card, requester, rowItem, row.key, serverOrigin, requestHeaders, onFocused, onOpen, heldKey, onMenu)
                        HomeRowStyle.POSTER -> PosterItem(card, HomeDimens.PosterWidth, requester, rowItem, row.key, serverOrigin, requestHeaders, onFocused, onOpen, heldKey, onMenu)
                        HomeRowStyle.TOP_TEN -> TopTenItem(card, index + 1, requester, rowItem, row.key, measurer, numberStyle, serverOrigin, requestHeaders, onFocused, onOpen, heldKey, onMenu)
                    }
                }
            }
        }
    }
}

@Composable
private fun WideItem(
    card: HomeCard, requester: FocusRequester?, rowItem: Int, rowKey: String, serverOrigin: String, requestHeaders: Map<String, String>,
    onFocused: (Int, String, HomeCard) -> Unit, onOpen: (HomeTarget) -> Unit, heldKey: String?, onMenu: (HomeMenuRequest) -> Unit,
) {
    TvWideCard(
        title = card.title,
        imageUrl = card.imageUrl,
        serverOrigin = serverOrigin,
        requestHeaders = requestHeaders,
        onClick = { onOpen(card.target) },
        progress = card.progress,
        focusRequester = requester,
        onFocused = { onFocused(rowItem, rowKey, card) },
        width = HomeDimens.WideWidth,
        captionTitle = card.title,
        captionLine = card.resume?.let { homeResumeText(it) },
        onLongPress = { bounds, back -> onMenu(HomeMenuRequest(card, rowKey, bounds, back)) },
        held = heldKey == card.key,
    )
}

@Composable
private fun PosterItem(
    card: HomeCard, width: Dp, requester: FocusRequester?, rowItem: Int, rowKey: String, serverOrigin: String, requestHeaders: Map<String, String>,
    onFocused: (Int, String, HomeCard) -> Unit, onOpen: (HomeTarget) -> Unit, heldKey: String?, onMenu: (HomeMenuRequest) -> Unit,
) {
    TvPosterCard(
        title = card.title,
        imageUrl = card.imageUrl,
        serverOrigin = serverOrigin,
        requestHeaders = requestHeaders,
        onClick = { onOpen(card.target) },
        focusRequester = requester,
        onFocused = { onFocused(rowItem, rowKey, card) },
        width = width,
        caption = remember(card.title, card.year) { captionOf(card) },
        // The Requested row names its titles, as the request may be far from here.
        captionAlways = rowKey == REQUESTED_ROW && card.request != null,
        mark = card.mark,
        onLongPress = { bounds, back -> onMenu(HomeMenuRequest(card, rowKey, bounds, back)) },
        held = heldKey == card.key,
    )
}

/** A poster with its rank as an outlined number behind its left edge. */
@Composable
private fun TopTenItem(
    card: HomeCard, rank: Int, requester: FocusRequester?, rowItem: Int, rowKey: String, measurer: TextMeasurer, style: TextStyle,
    serverOrigin: String, requestHeaders: Map<String, String>, onFocused: (Int, String, HomeCard) -> Unit, onOpen: (HomeTarget) -> Unit,
    heldKey: String?, onMenu: (HomeMenuRequest) -> Unit,
) {
    val number = remember(rank, measurer, style) { measurer.measure(rank.toString(), style) }
    val outline = MaterialTheme.colorScheme.onSurfaceVariant.copy(alpha = NUMBER_ALPHA)
    val page = MaterialTheme.colorScheme.background
    val measured = with(LocalDensity.current) { number.size.width.toDp() } - HomeDimens.TopTenNumberOverlap
    Row {
        Box(Modifier.width(maxOf(measured, HomeDimens.TopTenSlot)).height(HomeDimens.TopTenPosterHeight).outlinedNumber(number, outline, page, HomeDimens.TopTenNumberStroke))
        PosterItem(card, HomeDimens.TopTenPosterWidth, requester, rowItem, rowKey, serverOrigin, requestHeaders, onFocused, onOpen, heldKey, onMenu)
    }
}

/**
 * The number is laid out once and reaches a little under the poster, whatever its width. The page colour fills it over
 * the outline, so the strokes a digit is built from do not show where they cross.
 */
private fun Modifier.outlinedNumber(layout: TextLayoutResult, color: Color, fill: Color, stroke: Dp): Modifier = drawWithCache {
    val style = Stroke(stroke.toPx() * 2)
    val topLeft = Offset(size.width + HomeDimens.TopTenNumberOverlap.toPx() - layout.size.width, size.height - layout.firstBaseline)
    onDrawBehind {
        drawText(layout, color = color, topLeft = topLeft, drawStyle = style)
        drawText(layout, color = fill, topLeft = topLeft, drawStyle = Fill)
    }
}

private fun captionOf(card: HomeCard): String = card.year?.let { "${card.title} · $it" } ?: card.title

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

/** Keeps the focused card at the same place near the start of its row, like streaming apps. */
@OptIn(ExperimentalFoundationApi::class)
@Composable
internal fun rememberPinToStart(lead: Dp): BringIntoViewSpec {
    val px = with(LocalDensity.current) { lead.toPx() }
    return remember(px) {
        object : BringIntoViewSpec {
            override fun calculateScrollDistance(offset: Float, size: Float, containerSize: Float): Float = offset - px
        }
    }
}
