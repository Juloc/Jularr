package de.juloc.jularr.tv.search

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.padding
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.KeyboardArrowDown
import androidx.compose.runtime.Composable
import androidx.compose.runtime.Stable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.geometry.Rect
import androidx.compose.ui.layout.boundsInRoot
import androidx.compose.ui.layout.onGloballyPositioned
import de.juloc.jularr.tv.R
import de.juloc.jularr.tv.TvContentFilter
import de.juloc.jularr.tv.TvPillTab
import de.juloc.jularr.tv.home.HomeDimens
import de.juloc.jularr.tv.tvString

/** The four pills that open a menu. */
internal enum class SearchMenuKind { GENRE, YEAR, COUNTRY, SORT }

private val Types = listOf(TvContentFilter.ALL, TvContentFilter.MOVIES, TvContentFilter.SERIES, TvContentFilter.ANIME)

/** The remote's way onto the pills: the selected type is where the field sends it, every menu pill gets the remote back from its menu. */
@Stable
internal class SearchPillFocus {
    val types: Map<TvContentFilter, FocusRequester> = Types.associateWith { FocusRequester() }
    val menus: Map<SearchMenuKind, FocusRequester> = SearchMenuKind.entries.associateWith { FocusRequester() }
    private val bounds = mutableMapOf<SearchMenuKind, Rect>()

    fun report(kind: SearchMenuKind, rect: Rect) { bounds[kind] = rect }
    fun boundsOf(kind: SearchMenuKind): Rect? = bounds[kind]
}

/** The row under the field: the type pills, then genre, year, country and sort, each of them a pill that opens a small menu. */
@Composable
internal fun SearchPills(
    state: SearchUiState,
    focus: SearchPillFocus,
    onType: (TvContentFilter) -> Unit,
    onMenu: (SearchMenuKind) -> Unit,
    modifier: Modifier = Modifier,
) {
    val filters = state.filters
    // The server's text search knows no genre or country, so with a text those pills are not offered.
    val browsing = state.query.isBlank()
    Row(
        modifier.padding(top = SearchDimens.PillsTop),
        horizontalArrangement = Arrangement.spacedBy(HomeDimens.ChipGap),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Types.forEach { type ->
            TvPillTab(
                tvString(type.labelRes),
                selected = filters.type == type,
                onClick = { onType(type) },
                modifier = Modifier.focusRequester(focus.types.getValue(type)),
            )
        }
        if (browsing && state.options.genres.any { SearchTexts.genre(it) != null }) {
            MenuPill(SearchMenuKind.GENRE, filters.genre?.let { SearchTexts.genre(it) }?.let { tvString(it) } ?: tvString(R.string.tv_search_genre), filters.genre != null, focus, onMenu)
        }
        MenuPill(SearchMenuKind.YEAR, filters.year?.toString() ?: tvString(R.string.tv_search_year), filters.year != null, focus, onMenu)
        if (browsing && state.options.countries.any { SearchTexts.country(it) != null }) {
            MenuPill(SearchMenuKind.COUNTRY, filters.country?.let { SearchTexts.country(it) }?.let { tvString(it) } ?: tvString(R.string.tv_search_country), filters.country != null, focus, onMenu)
        }
        val sortName = SearchTexts.sort(filters.effectiveSort)?.let { tvString(it) }
        if (sortName != null && state.options.sorts.size > 1) {
            MenuPill(SearchMenuKind.SORT, sortName, filters.sort != null, focus, onMenu)
        }
    }
}

@Composable
private fun MenuPill(kind: SearchMenuKind, text: String, active: Boolean, focus: SearchPillFocus, onMenu: (SearchMenuKind) -> Unit) {
    TvPillTab(
        text,
        selected = active,
        onClick = { onMenu(kind) },
        modifier = Modifier
            .focusRequester(focus.menus.getValue(kind))
            .onGloballyPositioned { focus.report(kind, it.boundsInRoot()) },
        trailingIcon = Icons.Filled.KeyboardArrowDown,
    )
}
