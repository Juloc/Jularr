package de.juloc.jularr.tv

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.grid.GridCells
import androidx.compose.foundation.lazy.grid.GridItemSpan
import androidx.compose.foundation.lazy.grid.LazyGridScope
import androidx.compose.foundation.lazy.grid.LazyVerticalGrid
import androidx.compose.foundation.lazy.grid.items
import androidx.compose.foundation.lazy.grid.rememberLazyGridState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.outlined.Search
import androidx.compose.runtime.Composable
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
import androidx.compose.ui.draw.clip
import androidx.compose.ui.focus.FocusDirection
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.input.key.Key
import androidx.compose.ui.input.key.KeyEventType
import androidx.compose.ui.input.key.key
import androidx.compose.ui.input.key.onPreviewKeyEvent
import androidx.compose.ui.input.key.type
import androidx.compose.ui.platform.LocalFocusManager
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.focus.onFocusChanged
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.tv.material3.Icon
import androidx.tv.material3.MaterialTheme
import androidx.tv.material3.Text
import de.juloc.jularr.core.api.AppApiException
import de.juloc.jularr.core.api.catalog.TvCatalogV1Client
import de.juloc.jularr.core.model.AnimeSummary
import de.juloc.jularr.core.model.ClientLibrary
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.distinctUntilChanged

/**
 * One place to find something to watch. With no query it suggests what is popular right now and what is in
 * the library; with a query it shows library matches first and then the rest of the catalog, which can be requested.
 */
@Composable
fun TvSearchScreen(
    library: ClientLibrary,
    query: String,
    selectedFilter: TvContentFilter,
    serverOrigin: String,
    requestHeaders: Map<String, String>,
    focusMemory: TvFocusMemory,
    onQueryChange: (String) -> Unit,
    onFilterChange: (TvContentFilter) -> Unit,
    onAnime: (AnimeSummary) -> Unit,
    catalog: TvCatalogV1Client? = null,
    onCatalogWork: (workId: Long, seasonNumber: Int?) -> Unit = { _, _ -> },
    onUnauthorized: () -> Unit = {},
    serverQueryResults: Boolean = false,
    onLoadMore: (() -> Unit)? = null,
    pagingError: String? = null,
) {
    // clean-start performs query matching server-side, including aliases not present
    // in the summary card. Do not discard valid server results with a second local match.
    val results = remember(library, query, selectedFilter, serverQueryResults) {
        TvSearchFilter.matches(library.anime, if (serverQueryResults) "" else query, selectedFilter)
    }
    var hits by remember(catalog) { mutableStateOf<List<TvSearchHit>>(emptyList()) }
    LaunchedEffect(catalog, query, selectedFilter) {
        if (catalog == null) return@LaunchedEffect
        if (query.isNotBlank()) delay(350)
        hits = try {
            TvSearchCatalog(catalog).load(query, selectedFilter)
        } catch (cancel: CancellationException) {
            throw cancel
        } catch (failure: AppApiException) {
            if (failure.statusCode == 401) onUnauthorized()
            emptyList()
        } catch (_: Exception) {
            emptyList() // The catalog is optional; library results still show.
        }
    }
    val libraryIds = remember(results) { results.mapNotNull { it.id.toLongOrNull() }.toSet() }
    val catalogHits = remember(hits, libraryIds) { hits.filterNot { it.workId in libraryIds } }

    var focusedTitle by remember { mutableStateOf<Pair<String, String?>?>(null) }
    val searchFocus = remember { FocusRequester() }
    val gridState = rememberLazyGridState()
    val lastFocus = remember { focusMemory.recall("search") }
    val restoreIndex = results.indexOfFirst { lastFocus == "anime:${it.id}" }
    LaunchedEffect(Unit) {
        if (restoreIndex >= 0) return@LaunchedEffect
        repeat(10) {
            withFrameNanos { }
            if (runCatching { searchFocus.requestFocus() }.isSuccess) return@LaunchedEffect
        }
    }
    TvGridLoadMoreNearEnd(gridState, onLoadMore)

    Column(
        modifier = Modifier
            .fillMaxSize()
            .background(MaterialTheme.colorScheme.background)
            .padding(start = 34.dp, top = 28.dp),
        verticalArrangement = Arrangement.spacedBy(12.dp),
    ) {
        Row(
            modifier = Modifier.fillMaxWidth().padding(start = 14.dp, end = 48.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            TvSearchField(query, onQueryChange, searchFocus) { if (it) focusMemory.remember("search", "search-field") }
            Spacer(Modifier.weight(1f))
            focusedTitle?.let { (title, facts) ->
                Column(horizontalAlignment = Alignment.End, modifier = Modifier.width(360.dp)) {
                    Text(title, style = MaterialTheme.typography.titleLarge, color = MaterialTheme.colorScheme.onSurface,
                        maxLines = 1, overflow = TextOverflow.Ellipsis)
                    if (!facts.isNullOrBlank()) {
                        Text(facts, style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
                    }
                }
            }
        }
        Box(Modifier.padding(start = 10.dp)) {
            TvFilterChipRow(selectedFilter, focusMemory, "search", onFilterChange)
        }
        LazyVerticalGrid(
            columns = GridCells.Adaptive(112.dp),
            state = gridState,
            modifier = Modifier.fillMaxWidth().weight(1f),
            contentPadding = PaddingValues(start = 14.dp, end = 48.dp, top = 12.dp, bottom = 96.dp),
            horizontalArrangement = Arrangement.spacedBy(TvCardSize.RowSpacing),
            verticalArrangement = Arrangement.spacedBy(24.dp),
        ) {
            val searching = query.isNotBlank()
            if (!searching) catalogSection("Angesagt gerade", catalogHits, serverOrigin, requestHeaders, onCatalogWork) {
                focusedTitle = it
            }
            if (results.isNotEmpty()) {
                header(if (searching) "In deiner Bibliothek" else "Aus deiner Bibliothek")
                items(results, key = { "library:${it.id}" }) { anime ->
                    val requester = remember(anime.id) { FocusRequester() }
                    LaunchedEffect(anime.id) {
                        if (lastFocus == "anime:${anime.id}") runCatching { requester.requestFocus() }
                    }
                    TvPosterCard(
                        title = anime.title,
                        imageUrl = anime.coverImageUrl,
                        serverOrigin = serverOrigin,
                        requestHeaders = requestHeaders,
                        onClick = { onAnime(anime) },
                        focusRequester = requester,
                        fillWidth = true,
                        onFocused = {
                            focusMemory.remember("search", "anime:${anime.id}")
                            focusedTitle = anime.title to anime.seasonYear?.toString()
                        },
                    )
                }
            }
            if (searching) catalogSection("Mehr entdecken", catalogHits, serverOrigin, requestHeaders, onCatalogWork) {
                focusedTitle = it
            }
            pagingError?.let { message ->
                item(span = { GridItemSpan(maxLineSpan) }) { Text(message, color = MaterialTheme.colorScheme.error) }
            }
            if (searching && results.isEmpty() && catalogHits.isEmpty()) {
                item(span = { GridItemSpan(maxLineSpan) }) {
                    Text(
                        stringResource(R.string.tv_search_no_results, query),
                        style = MaterialTheme.typography.bodyLarge,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                }
            }
        }
    }
}

private fun LazyGridScope.header(title: String) {
    item(span = { GridItemSpan(maxLineSpan) }, contentType = "header") {
        Text(title, style = MaterialTheme.typography.titleMedium, color = MaterialTheme.colorScheme.onSurface)
    }
}

private fun LazyGridScope.catalogSection(
    title: String,
    hits: List<TvSearchHit>,
    serverOrigin: String,
    requestHeaders: Map<String, String>,
    onOpen: (Long, Int?) -> Unit,
    onFocused: (Pair<String, String?>) -> Unit,
) {
    if (hits.isEmpty()) return
    header(title)
    items(hits, key = { "catalog:${it.workId}:${it.seasonNumber}" }) { hit ->
        TvPosterCard(
            title = hit.title,
            imageUrl = hit.posterUrl,
            serverOrigin = serverOrigin,
            requestHeaders = requestHeaders,
            onClick = { onOpen(hit.workId, hit.seasonNumber) },
            fillWidth = true,
            onFocused = {
                onFocused(hit.title to listOfNotNull(
                    hit.releaseYear?.toString(), if (hit.inLibrary) "In deiner Bibliothek" else "Anfragbar",
                ).joinToString("   "))
            },
        )
    }
}

/** A quiet pill with a search icon; it brightens while the remote is on it. */
@Composable
private fun TvSearchField(
    value: String,
    onValueChange: (String) -> Unit,
    focusRequester: FocusRequester,
    onFocusChanged: (Boolean) -> Unit,
) {
    var focused by remember { mutableStateOf(false) }
    val focusManager = LocalFocusManager.current
    val scheme = MaterialTheme.colorScheme
    val content = if (focused) scheme.inverseOnSurface else scheme.onSurface
    BasicTextField(
        value = value,
        onValueChange = onValueChange,
        singleLine = true,
        textStyle = TextStyle(color = content, fontSize = 20.sp),
        cursorBrush = SolidColor(scheme.primary),
        modifier = Modifier
            .width(460.dp)
            .height(52.dp)
            .onFocusChanged {
                focused = it.isFocused
                onFocusChanged(it.isFocused)
            }
            .focusRequester(focusRequester)
            // A text field keeps the D-pad for its cursor; up and down must still leave it like any other control.
            .onPreviewKeyEvent { event ->
                if (event.type != KeyEventType.KeyDown) return@onPreviewKeyEvent false
                when (event.key) {
                    Key.DirectionDown -> focusManager.moveFocus(FocusDirection.Down)
                    Key.DirectionUp -> focusManager.moveFocus(FocusDirection.Up)
                    else -> false
                }
            }
            .clip(RoundedCornerShape(26.dp))
            .background(if (focused) scheme.inverseSurface else scheme.surfaceVariant),
        decorationBox = { inner ->
            Row(
                modifier = Modifier.fillMaxSize().padding(horizontal = 18.dp),
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(12.dp),
            ) {
                Icon(Icons.Outlined.Search, contentDescription = null, tint = content.copy(alpha = 0.8f), modifier = Modifier.size(22.dp))
                Box {
                    if (value.isEmpty()) {
                        Text(stringResource(R.string.tv_search_extended_placeholder), color = content.copy(alpha = 0.55f), fontSize = 20.sp)
                    }
                    inner()
                }
            }
        },
    )
}

@Composable
internal fun TvGridLoadMoreNearEnd(state: androidx.compose.foundation.lazy.grid.LazyGridState, onLoadMore: (() -> Unit)?) {
    val load by rememberUpdatedState(onLoadMore)
    LaunchedEffect(state) {
        snapshotFlow {
            val info = state.layoutInfo
            info.totalItemsCount > 0 && (info.visibleItemsInfo.lastOrNull()?.index ?: 0) >= info.totalItemsCount - 8
        }.distinctUntilChanged().collect { nearEnd -> if (nearEnd) load?.invoke() }
    }
}
