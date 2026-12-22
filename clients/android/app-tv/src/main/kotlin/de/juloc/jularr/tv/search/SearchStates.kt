package de.juloc.jularr.tv.search

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxScope
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.width
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.text.style.TextAlign
import androidx.tv.material3.MaterialTheme
import androidx.tv.material3.Text
import de.juloc.jularr.tv.R
import de.juloc.jularr.tv.TvLoadingCircle
import de.juloc.jularr.tv.TvPill
import de.juloc.jularr.tv.TvPillKind
import de.juloc.jularr.tv.tvString

/**
 * What stands in the place of the grid while it has nothing to show: the loading circle (only when no result is there yet, else the
 * last results stay and dim), nothing found, or a server that cannot be reached. The pill, if any, takes the first card's place for the remote.
 */
@Composable
internal fun BoxScope.SearchStates(state: SearchUiState, actions: SearchActions, start: FocusRequester) {
    if (state.cards.isNotEmpty()) return
    val scheme = MaterialTheme.colorScheme
    when {
        state.error == SearchError.Unreachable -> Message(tvString(R.string.tv_search_unreachable), tvString(R.string.tv_home_retry), actions.onRetry, start)
        state.error == SearchError.NotAllowed -> Message(tvString(R.string.tv_home_error_not_allowed), null, {}, start)
        state.loading || !state.loaded -> Box(Modifier.align(Alignment.Center)) { TvLoadingCircle(scheme.onSurfaceVariant) }
        else -> Message(
            tvString(R.string.tv_search_nothing),
            if (state.filters.narrowed) tvString(R.string.tv_search_reset) else null,
            actions.onReset,
            start,
        )
    }
}

@Composable
private fun BoxScope.Message(text: String, action: String?, onAction: () -> Unit, start: FocusRequester) {
    Column(
        Modifier.align(Alignment.Center).width(SearchDimens.MessageWidth),
        horizontalAlignment = Alignment.CenterHorizontally,
        verticalArrangement = Arrangement.spacedBy(SearchDimens.MessageGap),
    ) {
        Text(text, style = MaterialTheme.typography.bodyLarge, color = MaterialTheme.colorScheme.onSurfaceVariant, textAlign = TextAlign.Center, modifier = Modifier.fillMaxWidth())
        if (action != null) TvPill(action, onAction, Modifier.focusRequester(start), TvPillKind.Button)
    }
}

/** The lines of one pill's menu. The first line of genre, year and country clears the choice. */
@Composable
internal fun menuChoices(kind: SearchMenuKind, state: SearchUiState, actions: SearchActions, close: () -> Unit): List<SearchChoice> {
    val filters = state.filters
    fun <T> pick(value: T, apply: (T) -> Unit): () -> Unit = { close(); apply(value) }
    return when (kind) {
        SearchMenuKind.GENRE -> buildList {
            add(SearchChoice("any", tvString(R.string.tv_search_any_genre), filters.genre == null, onPick = pick(null, actions.onGenre)))
            state.options.genres.forEach { id ->
                SearchTexts.genre(id)?.let { add(SearchChoice("g$id", tvString(it), filters.genre == id, onPick = pick(id, actions.onGenre))) }
            }
        }
        SearchMenuKind.YEAR -> buildList {
            add(SearchChoice("any", tvString(R.string.tv_search_any_year), filters.year == null, onPick = pick(null, actions.onYear)))
            state.years.forEach { year -> add(SearchChoice("y$year", year.toString(), filters.year == year, onPick = pick(year, actions.onYear))) }
        }
        SearchMenuKind.COUNTRY -> buildList {
            add(SearchChoice("any", tvString(R.string.tv_search_any_country), filters.country == null, onPick = pick(null, actions.onCountry)))
            state.options.countries.forEach { code ->
                SearchTexts.country(code)?.let {
                    add(SearchChoice("c$code", tvString(it), filters.country == code, SearchTexts.flag(code), pick(code, actions.onCountry)))
                }
            }
        }
        SearchMenuKind.SORT -> state.options.sorts.mapNotNull { id ->
            SearchTexts.sort(id)?.let { SearchChoice("s$id", tvString(it), filters.effectiveSort == id, onPick = pick(id, actions.onSort)) }
        }
    }
}
