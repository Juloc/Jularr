package de.juloc.jularr.phone.search

import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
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
import de.juloc.jularr.R
import de.juloc.jularr.core.app.grid.GridState
import de.juloc.jularr.core.app.media.LoadError
import de.juloc.jularr.core.app.search.SearchFilters
import de.juloc.jularr.core.app.search.genresFor
import de.juloc.jularr.core.app.search.searchYears
import de.juloc.jularr.phone.grid.CardActions
import de.juloc.jularr.phone.grid.ChoiceSheet
import de.juloc.jularr.phone.grid.PillRow
import de.juloc.jularr.phone.grid.TypePills
import de.juloc.jularr.phone.ui.MessageState
import de.juloc.jularr.phone.ui.PhoneIcons
import de.juloc.jularr.phone.ui.Pill
import de.juloc.jularr.phone.ui.phoneString
import java.time.Year

internal class SearchCallbacks(
    val type: (String) -> Unit,
    val submit: (String) -> Unit,
    val filter: (SearchFilters) -> Unit,
    val more: () -> Unit,
    val retry: () -> Unit,
)

private enum class Sheet { GENRE, YEAR }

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
    val genres = genresFor(ui.filters.type, ui.genres).mapNotNull { id -> genreName(id)?.let { id to it } }
    Column(Modifier.fillMaxSize().statusBarsPadding()) {
        SearchField(text, requester, callbacks.type, callbacks.submit, { focused = it })
        PillRow {
            TypePills(ui.filters.type) { callbacks.filter(ui.filters.copy(type = it, genre = null)) }
            if (genres.isNotEmpty()) {
                val chosen = ui.filters.genre?.let(::genreName) ?: R.string.mobile_genre
                Pill(phoneString(chosen), ui.filters.genre != null, { sheet = Sheet.GENRE }, choice = true)
            }
            val year = ui.filters.year?.toString() ?: phoneString(R.string.mobile_year)
            Pill(year, ui.filters.year != null, { sheet = Sheet.YEAR }, choice = true)
        }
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
                text = phoneString(R.string.mobile_search_nothing_hint),
            )
            ui.asked.isEmpty() -> PopularGrid(grid, gridScroll, ui.onlyOwn, actions, callbacks.more)
            else -> ResultList(grid, listScroll, actions, callbacks.more)
        }
    }
    val close = { sheet = null }
    when (sheet) {
        Sheet.GENRE -> ChoiceSheet(
            phoneString(R.string.mobile_genre),
            listOf(phoneString(R.string.mobile_filter_all)) + genres.map { phoneString(it.second) },
            genres.indexOfFirst { it.first == ui.filters.genre } + 1,
            { callbacks.filter(ui.filters.copy(genre = genres.getOrNull(it - 1)?.first)) }, close,
        )
        Sheet.YEAR -> {
            val years = remember { searchYears(Year.now().value) }
            ChoiceSheet(
                phoneString(R.string.mobile_year),
                listOf(phoneString(R.string.mobile_filter_all)) + years.map { it.toString() },
                years.indexOf(ui.filters.year) + 1,
                { callbacks.filter(ui.filters.copy(year = years.getOrNull(it - 1))) }, close,
            )
        }
        null -> Unit
    }
}
