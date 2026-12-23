package de.juloc.jularr.phone.search

import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.lazy.LazyListState
import androidx.compose.foundation.lazy.grid.LazyGridState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.platform.LocalFocusManager
import androidx.compose.ui.unit.dp
import de.juloc.jularr.R
import de.juloc.jularr.core.app.grid.GridState
import de.juloc.jularr.core.app.media.LoadError
import de.juloc.jularr.core.app.search.SearchFilters
import de.juloc.jularr.core.app.search.SearchOrder
import de.juloc.jularr.core.app.search.genresFor
import de.juloc.jularr.core.app.search.searchOrders
import de.juloc.jularr.phone.filter.ActiveChip
import de.juloc.jularr.phone.filter.ActiveLine
import de.juloc.jularr.phone.filter.FilterButton
import de.juloc.jularr.phone.filter.FilterSheet
import de.juloc.jularr.phone.filter.GenreEntry
import de.juloc.jularr.phone.filter.KindSheet
import de.juloc.jularr.phone.filter.PageHead
import de.juloc.jularr.phone.filter.Pick
import de.juloc.jularr.phone.filter.genreChips
import de.juloc.jularr.phone.filter.genreRows
import de.juloc.jularr.phone.filter.ordered
import de.juloc.jularr.phone.filter.ratingPicks
import de.juloc.jularr.phone.filter.yearAndRatingChips
import de.juloc.jularr.phone.grid.CardActions
import de.juloc.jularr.phone.ui.MessageState
import de.juloc.jularr.phone.ui.PhoneIcons
import de.juloc.jularr.phone.ui.phoneString

internal class SearchCallbacks(
    val type: (String) -> Unit,
    val submit: (String) -> Unit,
    val filter: (SearchFilters) -> Unit,
    val more: () -> Unit,
    val retry: () -> Unit,
)

private enum class Sheet { FILTER, KIND }

@Composable
private fun orderLabel(order: SearchOrder): String = phoneString(
    when (order) {
        SearchOrder.POPULAR -> R.string.mobile_search_popular
        SearchOrder.RATING -> R.string.mobile_rating
        SearchOrder.NEWEST -> R.string.mobile_sort_newest
        SearchOrder.TITLE -> R.string.mobile_sort_title
    },
)

@Composable
internal fun SearchScreen(
    text: String,
    ui: SearchUi,
    grid: GridState,
    recent: List<String>,
    gridScroll: LazyGridState,
    listScroll: LazyListState,
    actions: CardActions,
    focus: Boolean,
    onFocused: () -> Unit,
    callbacks: SearchCallbacks,
) {
    val requester = remember { FocusRequester() }
    val manager = LocalFocusManager.current
    var focused by remember { mutableStateOf(false) }
    var sheet by rememberSaveable { mutableStateOf<Sheet?>(null) }
    LaunchedEffect(focus) {
        if (focus) {
            requester.requestFocus()
            onFocused()
        }
    }
    val filters = ui.filters
    // A text search knows no genres and has no order, so neither is offered while a text is typed.
    val typed = text.isNotBlank()
    val offered = if (typed) emptyList() else genresFor(filters.type, ui.genres) + filters.genres.with + filters.genres.without
    val entries = offered.distinct().mapNotNull { id -> genreName(id)?.let { GenreEntry(phoneString(it), id, listOf(id)) } }
    val genres = genreRows(ordered(entries), filters.genres) { callbacks.filter(filters.copy(genres = it)) }
    val orders = searchOrders(text).map { order ->
        Pick(orderLabel(order), order == filters.order) { callbacks.filter(filters.copy(order = order)) }
    }
    val order = if (typed || filters.order == SearchOrder.POPULAR) {
        null
    } else {
        ActiveChip(phoneString(R.string.mobile_sort_first, orderLabel(filters.order)), excluded = false) {
            callbacks.filter(filters.copy(order = SearchOrder.POPULAR))
        }
    }
    val chips = genreChips(genres) + yearAndRatingChips(
        filters.years, filters.minimumRating,
        { callbacks.filter(filters.copy(years = it)) }, { callbacks.filter(filters.copy(minimumRating = it)) },
    ) + listOfNotNull(order)
    val clear = { callbacks.filter(filters.reset()) }
    val open: (Sheet) -> Unit = {
        manager.clearFocus()
        sheet = it
    }
    val title = phoneString(R.string.mobile_tab_search)
    Column(Modifier.fillMaxSize().statusBarsPadding()) {
        PageHead(title, filters.type, { open(Sheet.KIND) })
        SearchField(text, requester, callbacks.type, callbacks.submit, { focused = it }) {
            FilterButton(chips.size, { open(Sheet.FILTER) })
        }
        ActiveLine(chips, clear)
        Spacer(Modifier.height(10.dp))
        val error = grid.error
        when {
            focused && text.isEmpty() && recent.isNotEmpty() -> RecentList(recent) {
                manager.clearFocus()
                callbacks.submit(it)
            }
            grid.cards.isEmpty() && error != null -> MessageState(
                phoneString(if (error == LoadError.NotAllowed) R.string.mobile_state_not_allowed else R.string.mobile_search_failed),
                icon = PhoneIcons.Offline,
                action = phoneString(R.string.mobile_state_retry).takeIf { error != LoadError.NotAllowed },
                onAction = callbacks.retry,
            )
            grid.cards.isEmpty() && !grid.loading -> MessageState(
                phoneString(R.string.mobile_search_nothing), icon = PhoneIcons.Search,
                text = phoneString(R.string.mobile_search_nothing_hint).takeIf { chips.isEmpty() },
                action = phoneString(R.string.mobile_filter_clear).takeIf { chips.isNotEmpty() },
                onAction = clear,
            )
            ui.asked.isEmpty() -> PopularGrid(grid, gridScroll, ui.onlyOwn, chips.isNotEmpty(), actions, callbacks.more)
            else -> ResultList(grid, listScroll, actions, callbacks.more)
        }
    }
    val close = { sheet = null }
    when (sheet) {
        Sheet.FILTER -> FilterSheet(
            genres, filters.years, { callbacks.filter(filters.copy(years = it)) },
            ratingPicks(filters.minimumRating) { callbacks.filter(filters.copy(minimumRating = it)) },
            seen = emptyList(), sorts = orders, onReset = clear, onDismiss = close,
        )
        Sheet.KIND -> KindSheet(title, filters.type, { callbacks.filter(filters.withType(it)) }, close)
        null -> Unit
    }
}
