package de.juloc.jularr.tv

import de.juloc.jularr.core.api.catalog.TvHomeRowV1
import androidx.compose.animation.Crossfade
import androidx.compose.animation.core.tween
import androidx.compose.foundation.ExperimentalFoundationApi
import androidx.compose.foundation.background
import androidx.compose.foundation.gestures.BringIntoViewSpec
import androidx.compose.foundation.gestures.LocalBringIntoViewSpec
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.aspectRatio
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
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.runtime.snapshotFlow
import androidx.compose.runtime.withFrameNanos
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.tv.material3.Button
import androidx.tv.material3.MaterialTheme
import androidx.tv.material3.Text
import de.juloc.jularr.core.api.catalog.TvContinueItemV1
import de.juloc.jularr.core.api.catalog.TvDiscoverCatalogItemV1
import de.juloc.jularr.core.api.catalog.TvDiscoverItemV1
import de.juloc.jularr.core.model.AnimeSummary
import de.juloc.jularr.core.model.ClientLibrary
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.distinctUntilChanged

/** What the top of Home shows for the card that has focus: its picture, name and a few facts. */
internal data class TvSpotlight(
    val title: String,
    val imageUrl: String?,
    val facts: List<String>,
    val overview: String?,
)

/** One card of a Home row: how it looks, what the spotlight says about it and what opens it. */
private class TvHomeCard(
    val focusKey: String,
    val title: String,
    val imageUrl: String?,
    val spotlight: TvSpotlight,
    val progress: Float? = null,
    val onClick: () -> Unit,
)

private class TvHomeRow(
    val key: String,
    val title: String,
    val wide: Boolean,
    val cards: List<TvHomeCard>,
    val onLoadMore: (() -> Unit)? = null,
)

/**
 * Home works like a streaming service: rows of bare posters, and the focused title fills the top of the
 * screen with its backdrop, name, a few facts and its story. The focused row stays at the same height
 * so the eye never has to hunt for the focus.
 */
@OptIn(ExperimentalFoundationApi::class)
@Composable
fun TvHomeScreen(
    library: ClientLibrary,
    serverOrigin: String,
    requestHeaders: Map<String, String>,
    error: String?,
    loading: Boolean,
    focusMemory: TvFocusMemory,
    onAnime: (AnimeSummary) -> Unit,
    v1ContinueWatching: List<TvContinueItemV1> = emptyList(),
    onContinueWork: (TvContinueItemV1) -> Unit = {},
    showV1Continue: Boolean = true,
    shelfOrder: List<Int> = listOf(1, 4, 5),
    serverRows: List<TvHomeRowV1>? = null,
    updateHint: TvUpdateHint? = null,
    onOpenUpdate: () -> Unit = {},
    onLoadMoreVideos: (() -> Unit)? = null,
    discoverFeeds: List<TvV1HomeVideoFeed> = emptyList(),
    onDiscoverItem: (TvDiscoverItemV1) -> Unit = {},
    onDiscoverCatalogItem: (TvV1HomeVideoFeed, TvDiscoverCatalogItemV1) -> Unit = { _, _ -> },
) {
    var filter by remember {
        mutableStateOf(TvContentFilter.entries.firstOrNull { it.name == focusMemory.recall("home-filter") } ?: TvContentFilter.ALL)
    }
    val restoringItem = remember { focusMemory.recall("home") }
    val continueTitle = tvString(R.string.tv_home_row_continue_watching)
    val seriesTitle = tvString(R.string.tv_home_row_series)
    val moviesTitle = tvString(R.string.tv_home_row_movies)

    val recentTitle = tvString(R.string.tv_home_row_recent)
    val rows = remember(library, filter, v1ContinueWatching, showV1Continue, shelfOrder, serverRows, discoverFeeds, onLoadMoreVideos) {
        val selected = library.anime.filter { filter.includes(it.format) }
        val (movies, series) = selected.partition { it.isMovie() }
        val feeds = discoverFeeds.filter { feed -> filter.includesFeed(feed) }
        fun libraryRow(key: String, title: String, entries: List<AnimeSummary>, more: (() -> Unit)?) =
            TvHomeRow(key, title, wide = false, cards = entries.map { libraryCard(it, onAnime) }, onLoadMore = more)
        fun continueRow(title: String) = if (showV1Continue && v1ContinueWatching.isNotEmpty()) {
            TvHomeRow("v1-continue", title, wide = true, cards = v1ContinueWatching.map { continueCard(it, onContinueWork) })
        } else null
        // The server's rows in its order and with its titles; a kind this app does not know is skipped.
        if (serverRows != null) return@remember buildList {
            serverRows.forEach { row ->
                when (row.kind) {
                    "continue" -> continueRow(row.title)?.let(::add)
                    "recent" -> if (selected.isNotEmpty()) add(libraryRow("recent", row.title, selected.take(20), null))
                    "discover" -> feeds.firstOrNull { it.scopeSlug == row.scopeSlug && it.feedTypeId == row.discoverFeedTypeId }?.let { feed ->
                        add(TvHomeRow("discover:${feed.key}", row.title, wide = false,
                            cards = discoverCards(feed, onDiscoverItem, onDiscoverCatalogItem)))
                    }
                    "series" -> if (series.isNotEmpty()) add(libraryRow("series", row.title, series, onLoadMoreVideos))
                    "movies" -> if (movies.isNotEmpty()) add(libraryRow("movies", row.title, movies, onLoadMoreVideos))
                }
            }
        }.filter { it.cards.isNotEmpty() }
        buildList {
            shelfOrder.forEach { shelf ->
                when (shelf) {
                    1 -> continueRow(continueTitle)?.let(::add)
                    4 -> if (selected.isNotEmpty()) add(libraryRow("recent", recentTitle, selected.take(20), null))
                    5 -> feeds.forEach { feed ->
                        add(TvHomeRow("discover:${feed.key}", tvV1HomeFeedTitle(feed), wide = false,
                            cards = discoverCards(feed, onDiscoverItem, onDiscoverCatalogItem)))
                    }
                }
            }
            if (series.isNotEmpty()) add(libraryRow("series", seriesTitle, series, onLoadMoreVideos))
            if (movies.isNotEmpty()) add(libraryRow("movies", moviesTitle, movies, onLoadMoreVideos))
        }.filter { it.cards.isNotEmpty() }
    }

    // The card the remote is on; the spotlight follows it only once the remote rests, so fast scrolling
    // through a row does not fetch a backdrop for every poster on the way.
    var focusedCard by remember { mutableStateOf<TvSpotlight?>(null) }
    var spotlight by remember { mutableStateOf<TvSpotlight?>(null) }
    LaunchedEffect(rows) { if (spotlight == null) spotlight = rows.firstOrNull()?.cards?.firstOrNull()?.spotlight }
    LaunchedEffect(focusedCard) {
        val next = focusedCard ?: return@LaunchedEffect
        delay(220)
        spotlight = next
    }

    val firstCard = remember { FocusRequester() }
    val listState = rememberLazyListState()
    val restoreRow = rows.indexOfFirst { row -> row.cards.any { it.focusKey == restoringItem } }
    LaunchedEffect(restoreRow) { if (restoreRow >= 0) listState.scrollToItem(restoreRow + 1) }
    // Start on the first card; it exists only after the rows' first layout, so retry for a few frames.
    LaunchedEffect(rows.isNotEmpty()) {
        if (rows.isEmpty() || restoreRow >= 0) return@LaunchedEffect
        repeat(10) {
            withFrameNanos { }
            if (runCatching { firstCard.requestFocus() }.isSuccess) return@LaunchedEffect
        }
    }

    Box(Modifier.fillMaxSize().background(MaterialTheme.colorScheme.background)) {
        TvBackdrop(spotlight?.imageUrl, serverOrigin, requestHeaders)
        Column(Modifier.fillMaxSize()) {
            Box(Modifier.padding(start = 44.dp, top = 24.dp)) {
                TvFilterChipRow(filter, focusMemory, "home") {
                    filter = it
                    focusMemory.remember("home-filter", it.name)
                }
            }
            TvSpotlightText(spotlight, Modifier.padding(start = 48.dp, top = 8.dp, end = 48.dp).height(156.dp))
            CompositionLocalProvider(LocalBringIntoViewSpec provides rememberPinToStart(44.dp)) {
                LazyColumn(
                    state = listState,
                    modifier = Modifier.weight(1f).fillMaxWidth(),
                    contentPadding = PaddingValues(start = 34.dp, top = 20.dp, bottom = 120.dp),
                    verticalArrangement = Arrangement.spacedBy(4.dp),
                ) {
                    error?.let { message ->
                        item(key = "error") { Text(message, color = MaterialTheme.colorScheme.error) }
                    }
                    // A newer app: one press opens the update screen, which downloads, checks and installs it.
                    updateHint?.let { hint ->
                        item(key = "update-hint") {
                            Button(onClick = onOpenUpdate, modifier = Modifier.padding(start = 10.dp, bottom = 8.dp)) {
                                Text(when (hint) {
                                    is TvUpdateHint.Required -> tvString(R.string.tv_update_hint_required)
                                    is TvUpdateHint.Available -> tvString(R.string.tv_update_hint_available, hint.version)
                                })
                            }
                        }
                    }
                    rows.forEachIndexed { index, row ->
                        item(key = row.key) {
                            TvHomeCardRow(
                                row = row,
                                restoringItem = restoringItem,
                                initialFocus = if (index == 0) firstCard else null,
                                serverOrigin = serverOrigin,
                                requestHeaders = requestHeaders,
                                onFocused = { card ->
                                    focusMemory.remember("home", card.focusKey)
                                    focusedCard = card.spotlight
                                },
                            )
                        }
                    }
                    if (rows.isEmpty() && !loading) item(key = "empty") {
                        Text(
                            tvString(if (library.anime.isEmpty()) R.string.tv_home_empty else R.string.tv_home_no_media_of_type),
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
private fun TvHomeCardRow(
    row: TvHomeRow,
    restoringItem: String?,
    initialFocus: FocusRequester?,
    serverOrigin: String,
    requestHeaders: Map<String, String>,
    onFocused: (TvHomeCard) -> Unit,
) {
    val rowState = rememberLazyListState()
    val restoreIndex = row.cards.indexOfFirst { it.focusKey == restoringItem }
    LaunchedEffect(restoreIndex) { if (restoreIndex >= 0) rowState.scrollToItem(restoreIndex) }
    TvLoadMoreNearEnd(rowState, row.cards.size, row.onLoadMore)
    Column(verticalArrangement = Arrangement.spacedBy(2.dp)) {
        Text(
            row.title,
            style = MaterialTheme.typography.titleMedium,
            color = MaterialTheme.colorScheme.onSurface,
            modifier = Modifier.padding(start = 14.dp),
        )
        CompositionLocalProvider(LocalBringIntoViewSpec provides rememberPinToStart(14.dp)) {
        LazyRow(
            state = rowState,
            horizontalArrangement = Arrangement.spacedBy(TvCardSize.RowSpacing),
            contentPadding = TvRowPadding,
        ) {
            itemsIndexed(row.cards, key = { _, card -> card.focusKey }) { index, card ->
                val requester = remember(card.focusKey) {
                    if (index == 0 && initialFocus != null) initialFocus else FocusRequester()
                }
                LaunchedEffect(card.focusKey, restoringItem) {
                    if (card.focusKey == restoringItem) runCatching { requester.requestFocus() }
                }
                if (row.wide) {
                    TvWideCard(card.title, card.imageUrl, serverOrigin, requestHeaders, card.onClick,
                        progress = card.progress, focusRequester = requester, onFocused = { onFocused(card) })
                } else {
                    TvPosterCard(card.title, card.imageUrl, serverOrigin, requestHeaders, card.onClick,
                        focusRequester = requester, onFocused = { onFocused(card) })
                }
            }
        }
        }
    }
}

/** Asks for the next page while a few cards are still ahead, so the end of a row is never a wall. */
@Composable
private fun TvLoadMoreNearEnd(state: LazyListState, count: Int, onLoadMore: (() -> Unit)?) {
    val load by rememberUpdatedState(onLoadMore)
    LaunchedEffect(state, count) {
        snapshotFlow { (state.layoutInfo.visibleItemsInfo.lastOrNull()?.index ?: 0) >= count - 4 }
            .distinctUntilChanged()
            .collect { nearEnd -> if (nearEnd && count > 0) load?.invoke() }
    }
}

/** A title's backdrop on the top right of the page, fading into the page under the text and towards the bottom. */
@Composable
internal fun TvBackdrop(imageUrl: String?, serverOrigin: String, requestHeaders: Map<String, String>) {
    val background = MaterialTheme.colorScheme.background
    Box(Modifier.fillMaxWidth().aspectRatio(16f / 9f)) {
        Crossfade(imageUrl, animationSpec = tween(450), label = "backdrop") { url ->
            if (url != null) {
                Box(Modifier.fillMaxSize()) {
                    TvArtwork(url, serverOrigin, requestHeaders, contentDescription = null,
                        modifier = Modifier.align(Alignment.TopEnd).fillMaxWidth(0.72f).aspectRatio(16f / 9f))
                }
            }
        }
        Box(Modifier.fillMaxSize().background(Brush.horizontalGradient(
            0.0f to background, 0.30f to background, 0.62f to background.copy(alpha = 0.35f), 1.0f to Color.Transparent)))
        Box(Modifier.fillMaxSize().background(Brush.verticalGradient(
            0.0f to Color.Transparent, 0.45f to background.copy(alpha = 0.25f), 0.72f to background)))
    }
}

@Composable
private fun TvSpotlightText(spotlight: TvSpotlight?, modifier: Modifier) {
    Column(modifier.fillMaxWidth(0.5f), verticalArrangement = Arrangement.spacedBy(10.dp, Alignment.Bottom)) {
        if (spotlight == null) return@Column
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
private fun rememberPinToStart(lead: androidx.compose.ui.unit.Dp): BringIntoViewSpec {
    val px = with(androidx.compose.ui.platform.LocalDensity.current) { lead.toPx() }
    return remember(px) {
        object : BringIntoViewSpec {
            override fun calculateScrollDistance(offset: Float, size: Float, containerSize: Float): Float = offset - px
        }
    }
}

/** Room around a card row for the focused card's growth and glow. */
internal val TvRowPadding = PaddingValues(vertical = 14.dp, horizontal = 14.dp)

private fun AnimeSummary.isMovie() =
    format.equals("MOVIE", ignoreCase = true) || format.equals("ANIME_MOVIE", ignoreCase = true)

private fun TvContentFilter.includesFeed(feed: TvV1HomeVideoFeed) = when (this) {
    TvContentFilter.ALL -> true
    TvContentFilter.ANIME -> feed.mediaSubtypeId == 1
    TvContentFilter.SERIES -> feed.mediaTypeId == 2
    TvContentFilter.MOVIES -> feed.mediaTypeId == 1
}

private fun libraryCard(anime: AnimeSummary, onAnime: (AnimeSummary) -> Unit) = TvHomeCard(
    focusKey = "anime:${anime.id}",
    title = anime.title,
    imageUrl = anime.coverImageUrl,
    spotlight = TvSpotlight(
        title = anime.title,
        imageUrl = anime.bannerImageUrl ?: anime.coverImageUrl,
        facts = listOfNotNull(
            anime.seasonYear?.toString(),
            anime.episodeCount.takeIf { it > 1 && !anime.isMovie() }?.let { "$it Folgen" },
        ),
        overview = null,
    ),
    onClick = { onAnime(anime) },
)

private fun continueCard(item: TvContinueItemV1, onContinue: (TvContinueItemV1) -> Unit): TvHomeCard {
    val episode = listOfNotNull(
        item.parentUnitNumber?.stripTrailingZeros()?.toPlainString()?.let { "Staffel $it" },
        item.unitNumber?.stripTrailingZeros()?.toPlainString()?.let { "Folge $it" },
    )
    val remaining = item.durationMs?.takeIf { it > item.positionMs }?.let { (it - item.positionMs) / 60_000 }
    return TvHomeCard(
        focusKey = "v1continue:${item.mediaAssetId}",
        title = item.title,
        imageUrl = item.posterUrl,
        progress = item.durationMs?.takeIf { it > 0 }?.let { (item.positionMs.toFloat() / it).coerceIn(0f, 1f) },
        spotlight = TvSpotlight(
            title = item.title,
            imageUrl = item.posterUrl,
            facts = episode + listOfNotNull(remaining?.takeIf { it > 0 }?.let { "Noch $it Min." }),
            overview = null,
        ),
        onClick = { onContinue(item) },
    )
}

private fun discoverCards(
    feed: TvV1HomeVideoFeed,
    onItem: (TvDiscoverItemV1) -> Unit,
    onCatalogItem: (TvV1HomeVideoFeed, TvDiscoverCatalogItemV1) -> Unit,
): List<TvHomeCard> =
    if (feed.isCatalog) feed.catalogItems.map { item ->
        TvHomeCard(
            focusKey = tvV1HomeCatalogFocusKey(feed, item),
            title = item.title,
            imageUrl = item.posterUrl,
            spotlight = TvSpotlight(item.title, item.posterUrl, listOfNotNull(item.releaseYear?.toString(), item.author), null),
            onClick = { onCatalogItem(feed, item) },
        )
    } else feed.items.map { item ->
        TvHomeCard(
            focusKey = "discover:${feed.key}:${item.mediaTypeId}:${item.workId}",
            title = item.title,
            imageUrl = item.posterUrl ?: item.backdropUrl,
            spotlight = TvSpotlight(
                title = item.title,
                imageUrl = item.backdropUrl ?: item.posterUrl,
                facts = listOfNotNull(
                    item.releaseYear?.toString(),
                    if (item.mediaStateTypeId == MEDIA_STATE_AVAILABLE) "In deiner Bibliothek" else null,
                ),
                overview = item.overview,
            ),
            onClick = { onItem(item) },
        )
    }
