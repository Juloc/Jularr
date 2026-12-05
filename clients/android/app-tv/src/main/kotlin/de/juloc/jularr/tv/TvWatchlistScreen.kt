package de.juloc.jularr.tv

import androidx.activity.compose.BackHandler
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.grid.GridCells
import androidx.compose.foundation.lazy.grid.LazyVerticalGrid
import androidx.compose.foundation.lazy.grid.items as gridItems
import androidx.compose.foundation.lazy.grid.rememberLazyGridState
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.Sort
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.tv.material3.Button
import androidx.tv.material3.MaterialTheme
import androidx.tv.material3.Text
import de.juloc.jularr.core.api.catalog.TvCollectionV1
import de.juloc.jularr.core.model.ContinueWatchingItem
import de.juloc.jularr.core.model.WatchlistItem
import java.util.Locale

internal enum class TvWatchlistCategory(val labelRes: Int) {
    ALL(R.string.tv_home_filter_all),
    ANIME(R.string.tv_home_filter_anime),
    SERIES(R.string.tv_home_filter_series),
    MOVIES(R.string.tv_home_filter_movies),
    BOOKS(R.string.tv_watchlist_filter_books);

    fun includes(item: WatchlistItem): Boolean = when (this) {
        ALL -> true
        ANIME -> item.mediaType.equals("anime", ignoreCase = true)
        SERIES -> item.mediaType.equals("tv", ignoreCase = true)
        MOVIES -> item.mediaType.equals("movie", ignoreCase = true) ||
            (item.mediaType.equals("anime", ignoreCase = true) &&
                item.format.equals("MOVIE", ignoreCase = true))
        BOOKS -> item.mediaType.equals("book", ignoreCase = true) ||
            item.mediaType.equals("light-novel", ignoreCase = true)
    }
}

enum class TvWatchlistSort(val labelRes: Int) {
    NEWEST(R.string.tv_watchlist_sort_newest),
    OLDEST(R.string.tv_watchlist_sort_oldest),
    TITLE_ASC(R.string.tv_watchlist_sort_title_asc),
    TITLE_DESC(R.string.tv_watchlist_sort_title_desc),
}

internal fun watchlistVisibleItems(
    entries: List<WatchlistItem>,
    category: TvWatchlistCategory,
    sort: TvWatchlistSort,
): List<WatchlistItem> {
    val filtered = entries.filter(category::includes)
    return when (sort) {
        TvWatchlistSort.NEWEST -> filtered.sortedWith(
            compareByDescending<WatchlistItem> { it.addedAtUtc }
                .thenBy { it.title.lowercase(Locale.ROOT) },
        )
        TvWatchlistSort.OLDEST -> filtered.sortedWith(
            compareBy<WatchlistItem> { it.addedAtUtc == null }
                .thenBy { it.addedAtUtc }
                .thenBy { it.title.lowercase(Locale.ROOT) },
        )
        TvWatchlistSort.TITLE_ASC -> filtered.sortedWith(
            compareBy<WatchlistItem> { it.title.lowercase(Locale.ROOT) }.thenBy { it.id },
        )
        TvWatchlistSort.TITLE_DESC -> filtered.sortedWith(
            compareByDescending<WatchlistItem> { it.title.lowercase(Locale.ROOT) }.thenBy { it.id },
        )
    }
}

internal fun watchlistStatusLabel(status: String?): Int? = when (status?.trim()?.uppercase(Locale.ROOT)) {
    "RELEASING", "AIRING", "CURRENTLY_RELEASING" -> R.string.tv_watchlist_status_airing
    "RETURNING_SERIES", "CONTINUING", "IN_PRODUCTION" -> R.string.tv_watchlist_status_continuing
    "FINISHED", "ENDED" -> R.string.tv_watchlist_status_ended
    "NOT_YET_RELEASED", "NOT_YET_AIRED", "UPCOMING" -> R.string.tv_watchlist_status_upcoming
    "HIATUS" -> R.string.tv_watchlist_status_hiatus
    "CANCELLED", "CANCELED" -> R.string.tv_watchlist_status_cancelled
    else -> null
}

@Composable
fun TvWatchlistScreen(
    entries: List<WatchlistItem>,
    supported: Boolean,
    continueWatching: List<ContinueWatchingItem>,
    serverOrigin: String,
    requestHeaders: Map<String, String>,
    focusMemory: TvFocusMemory,
    onOpenAnime: (animeId: String) -> Unit,
    onOpenVideoWork: ((workId: String) -> Unit)? = null,
    onLoadMore: (() -> Unit)? = null,
    pagingError: String? = null,
    collections: List<TvCollectionV1> = emptyList(),
    selectedCollectionId: Long? = null,
    onSelectCollection: (Long?) -> Unit = {},
    collectionLoading: Boolean = false,
    collectionError: String? = null,
    serverSort: TvWatchlistSort? = null,
    onServerSortChange: (TvWatchlistSort) -> Unit = {},
) {
    if (!supported) {
        TvCenteredPanel(
            title = stringResource(R.string.tv_watchlist_title),
            description = stringResource(R.string.tv_watchlist_unavailable),
            content = {},
        )
        return
    }

    var category by remember {
        mutableStateOf(
            TvWatchlistCategory.entries.firstOrNull {
                it.name == focusMemory.recall("watchlist-filter")
            } ?: TvWatchlistCategory.ALL,
        )
    }
    var localSort by remember {
        mutableStateOf(
            TvWatchlistSort.entries.firstOrNull {
                it.name == focusMemory.recall("watchlist-sort")
            } ?: TvWatchlistSort.NEWEST,
        )
    }
    // The TV's collection endpoint is explicitly video-scoped. A previously
    // selected Books filter must not make a non-empty video collection appear
    // empty, nor should Books be offered as a valid filter for that collection.
    LaunchedEffect(selectedCollectionId, serverSort) {
        if ((selectedCollectionId != null || serverSort != null) && category == TvWatchlistCategory.BOOKS) {
            category = TvWatchlistCategory.ALL
        }
    }
    val sort = serverSort ?: localSort
    val sortOptions = if (serverSort != null) listOf(TvWatchlistSort.NEWEST, TvWatchlistSort.TITLE_ASC) else TvWatchlistSort.entries
    var infoEntry by remember { mutableStateOf<WatchlistItem?>(null) }
    var focusRevision by remember { mutableStateOf(0) }
    var focusedTitle by remember { mutableStateOf<WatchlistItem?>(null) }
    val infoFocus = remember { FocusRequester() }
    val restoreId = remember { focusMemory.recall("watchlist") }
    val gridState = rememberLazyGridState()
    val visible = remember(entries, category, sort, serverSort) {
        if (serverSort != null) entries.filter(category::includes) // Server supplies global order across pages.
        else watchlistVisibleItems(entries, category, sort)
    }
    val restoreIndex = visible.indexOfFirst { "item:${it.id}" == restoreId }
    LaunchedEffect(restoreIndex, category, sort) {
        if (restoreIndex >= 0) gridState.scrollToItem(restoreIndex) else gridState.scrollToItem(0)
    }
    LaunchedEffect(infoEntry?.id) {
        if (infoEntry != null) runCatching { infoFocus.requestFocus() }
    }
    TvGridLoadMoreNearEnd(gridState, onLoadMore)
    BackHandler(enabled = infoEntry != null || selectedCollectionId != null) {
        when {
            infoEntry != null -> {
                infoEntry = null
                focusRevision += 1
            }
            selectedCollectionId != null -> onSelectCollection(null)
        }
    }

    Box(Modifier.fillMaxSize().background(MaterialTheme.colorScheme.background)) {
        Column(
            modifier = Modifier.fillMaxSize().padding(start = 44.dp, top = 28.dp),
            verticalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            Row(Modifier.fillMaxWidth().padding(end = 48.dp), verticalAlignment = Alignment.CenterVertically) {
                LazyRow(horizontalArrangement = Arrangement.spacedBy(8.dp), contentPadding = PaddingValues(vertical = 6.dp)) {
                    items(
                        TvWatchlistCategory.entries.filter {
                            (selectedCollectionId == null && serverSort == null) || it != TvWatchlistCategory.BOOKS
                        },
                        key = { it.name },
                    ) { option ->
                        TvPillTab(stringResource(option.labelRes), category == option, onClick = {
                            category = option
                            focusMemory.remember("watchlist-filter", option.name)
                        })
                    }
                    if (selectedCollectionId == null) item(key = "sort") {
                        // One press moves to the next order; no menu to open and close.
                        TvPillTab(stringResource(sort.labelRes), selected = false, icon = Icons.AutoMirrored.Filled.Sort, onClick = {
                            val next = sortOptions[(sortOptions.indexOf(sort) + 1) % sortOptions.size]
                            if (serverSort != null) onServerSortChange(next) else localSort = next
                            focusMemory.remember("watchlist-sort", next.name)
                        })
                    }
                }
                Spacer(Modifier.weight(1f))
                focusedTitle?.let { entry ->
                    Column(horizontalAlignment = Alignment.End, modifier = Modifier.width(340.dp)) {
                        Text(entry.title, style = MaterialTheme.typography.titleLarge, color = MaterialTheme.colorScheme.onSurface,
                            maxLines = 1, overflow = TextOverflow.Ellipsis)
                        watchlistStatusLabel(entry.status)?.let {
                            Text(stringResource(it), style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
                        }
                    }
                }
            }
            if (collections.isNotEmpty()) {
                LazyRow(horizontalArrangement = Arrangement.spacedBy(8.dp), contentPadding = PaddingValues(vertical = 2.dp)) {
                    item(key = "all-favorites") {
                        TvPillTab("Alle Favoriten", selectedCollectionId == null, onClick = { onSelectCollection(null) })
                    }
                    items(collections, key = { "collection:${it.id}" }) { collection ->
                        TvPillTab(collection.name, collection.id == selectedCollectionId, onClick = { onSelectCollection(collection.id) })
                    }
                }
            }
            listOfNotNull(collectionError, pagingError).forEach { Text(it, color = MaterialTheme.colorScheme.error) }

            when {
                collectionLoading -> Unit
                entries.isEmpty() -> TvQuietMessage(stringResource(R.string.tv_watchlist_empty))
                visible.isEmpty() -> TvQuietMessage(stringResource(R.string.tv_watchlist_filter_empty))
                else -> LazyVerticalGrid(
                    columns = GridCells.Adaptive(112.dp),
                    state = gridState,
                    modifier = Modifier.weight(1f).fillMaxWidth(),
                    contentPadding = PaddingValues(start = 4.dp, end = 48.dp, top = 12.dp, bottom = 96.dp),
                    horizontalArrangement = Arrangement.spacedBy(TvCardSize.RowSpacing),
                    verticalArrangement = Arrangement.spacedBy(24.dp),
                ) {
                    gridItems(visible, key = { it.id }) { entry ->
                        val requester = remember(entry.id) { FocusRequester() }
                        LaunchedEffect(entry.id, restoreId, category, sort, focusRevision) {
                            if ("item:${entry.id}" == (if (focusRevision > 0) focusMemory.recall("watchlist") else restoreId)) {
                                runCatching { requester.requestFocus() }
                            }
                        }
                        TvPosterCard(
                            title = entry.title,
                            imageUrl = entry.artworkUrl,
                            serverOrigin = serverOrigin,
                            requestHeaders = requestHeaders,
                            focusRequester = requester,
                            fillWidth = true,
                            onFocused = {
                                focusedTitle = entry
                                focusMemory.remember("watchlist", "item:${entry.id}")
                            },
                            onClick = {
                                val playableId = entry.localMediaId?.takeIf { entry.mediaType.equals("anime", ignoreCase = true) }
                                val workId = entry.localMediaId
                                when {
                                    playableId != null -> onOpenAnime(playableId)
                                    workId != null && onOpenVideoWork != null -> onOpenVideoWork(workId)
                                    else -> infoEntry = entry
                                }
                            },
                        )
                    }
                }
            }
        }

        infoEntry?.let { item ->
            Box(
                modifier = Modifier.fillMaxSize().background(MaterialTheme.colorScheme.scrim),
                contentAlignment = Alignment.Center,
            ) {
                Column(
                    modifier = Modifier.width(430.dp)
                        .clip(RoundedCornerShape(18.dp))
                        .background(MaterialTheme.colorScheme.surface)
                        .padding(28.dp),
                    verticalArrangement = Arrangement.spacedBy(16.dp),
                ) {
                    Text(item.title, style = MaterialTheme.typography.headlineSmall, color = MaterialTheme.colorScheme.onSurface)
                    Text(
                        stringResource(
                            if (item.availability == "in_library") R.string.tv_watchlist_unsupported_media
                            else R.string.tv_watchlist_not_in_library,
                        ),
                        style = MaterialTheme.typography.bodyLarge,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                    Button(
                        onClick = {
                            infoEntry = null
                            focusRevision += 1
                        },
                        modifier = Modifier.focusRequester(infoFocus),
                    ) {
                        Text(stringResource(R.string.tv_action_back))
                    }
                }
            }
        }
    }
}

@Composable
private fun TvQuietMessage(text: String) {
    Text(
        text,
        style = MaterialTheme.typography.bodyLarge,
        color = MaterialTheme.colorScheme.onSurfaceVariant,
        modifier = Modifier.padding(start = 4.dp, top = 24.dp),
    )
}
