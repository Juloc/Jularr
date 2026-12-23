package de.juloc.jularr.phone.library

import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.lazy.grid.LazyGridState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import de.juloc.jularr.R
import de.juloc.jularr.core.app.grid.GridState
import de.juloc.jularr.core.app.library.LibraryQuery
import de.juloc.jularr.core.app.library.LibrarySeen
import de.juloc.jularr.core.app.library.LibrarySort
import de.juloc.jularr.core.app.media.LoadError
import de.juloc.jularr.core.app.media.TagPlace
import de.juloc.jularr.phone.grid.CardActions
import de.juloc.jularr.phone.grid.ChoiceSheet
import de.juloc.jularr.phone.grid.PillRow
import de.juloc.jularr.phone.grid.TitleGridView
import de.juloc.jularr.phone.grid.TypePills
import de.juloc.jularr.phone.ui.MessageState
import de.juloc.jularr.phone.ui.PhoneIcons
import de.juloc.jularr.phone.ui.Pill
import de.juloc.jularr.phone.ui.phoneString

private enum class Sheet { GENRE, SORT, SEEN }

private fun sortLabel(sort: LibrarySort) = when (sort) {
    LibrarySort.ADDED -> R.string.mobile_sort_added
    LibrarySort.TITLE -> R.string.mobile_sort_title
    LibrarySort.YEAR -> R.string.mobile_sort_year
    LibrarySort.RATING -> R.string.mobile_rating
}

private fun seenLabel(seen: LibrarySeen) = when (seen) {
    LibrarySeen.ALL -> R.string.mobile_filter_all
    LibrarySeen.UNSEEN -> R.string.mobile_seen_unseen
    LibrarySeen.SEEN -> R.string.mobile_seen_seen
}

@Composable
internal fun LibraryScreen(
    query: LibraryQuery,
    genres: List<String>,
    grid: GridState,
    scroll: LazyGridState,
    actions: CardActions,
    onChoose: (LibraryQuery) -> Unit,
    onMore: () -> Unit,
    onRetry: () -> Unit,
) {
    var sheet by rememberSaveable { mutableStateOf<Sheet?>(null) }
    Column(Modifier.fillMaxSize().statusBarsPadding()) {
        PillRow {
            TypePills(query.type) { onChoose(query.withType(it)) }
            if (genres.isNotEmpty()) {
                Pill(query.genre ?: phoneString(R.string.mobile_genre), query.genre != null, { sheet = Sheet.GENRE }, choice = true)
            }
            Pill(phoneString(sortLabel(query.sort)), false, { sheet = Sheet.SORT }, choice = true)
            val seen = if (query.seen == LibrarySeen.ALL) R.string.mobile_seen else seenLabel(query.seen)
            Pill(phoneString(seen), query.seen != LibrarySeen.ALL, { sheet = Sheet.SEEN }, choice = true)
        }
        val error = grid.error
        when {
            grid.cards.isEmpty() && error != null -> MessageState(
                phoneString(if (error == LoadError.NotAllowed) R.string.mobile_state_not_allowed else R.string.mobile_state_offline),
                icon = PhoneIcons.Offline,
                action = phoneString(R.string.mobile_state_retry).takeIf { error != LoadError.NotAllowed },
                onAction = onRetry,
            )
            grid.cards.isEmpty() && !grid.loading -> MessageState(phoneString(R.string.mobile_library_empty), icon = PhoneIcons.Library)
            else -> TitleGridView(
                grid.cards, scroll, grid.loading, grid.loadingMore, onMore, actions, tag = TagPlace.COUNT_ONLY,
            )
        }
    }
    val close = { sheet = null }
    when (sheet) {
        Sheet.GENRE -> ChoiceSheet(
            phoneString(R.string.mobile_genre),
            listOf(phoneString(R.string.mobile_filter_all)) + genres,
            genres.indexOf(query.genre) + 1,
            { onChoose(query.withGenre(genres.getOrNull(it - 1))) }, close,
        )
        Sheet.SORT -> ChoiceSheet(
            phoneString(R.string.mobile_sort), LibrarySort.entries.map { phoneString(sortLabel(it)) },
            query.sort.ordinal, { onChoose(query.copy(sort = LibrarySort.entries[it])) }, close,
        )
        Sheet.SEEN -> ChoiceSheet(
            phoneString(R.string.mobile_seen), LibrarySeen.entries.map { phoneString(seenLabel(it)) },
            query.seen.ordinal, { onChoose(query.copy(seen = LibrarySeen.entries[it])) }, close,
        )
        null -> Unit
    }
}
