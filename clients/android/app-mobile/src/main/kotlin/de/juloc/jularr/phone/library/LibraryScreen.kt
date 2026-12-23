package de.juloc.jularr.phone.library

import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.lazy.grid.LazyGridState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import de.juloc.jularr.R
import de.juloc.jularr.core.app.grid.GridState
import de.juloc.jularr.core.app.library.LibraryQuery
import de.juloc.jularr.core.app.library.LibrarySeen
import de.juloc.jularr.core.app.library.LibrarySort
import de.juloc.jularr.core.app.media.LoadError
import de.juloc.jularr.core.app.media.TagPlace
import de.juloc.jularr.core.app.media.firstGenreIdOfWord
import de.juloc.jularr.core.app.media.genreIdOfWord
import de.juloc.jularr.core.app.media.sameGenres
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
import de.juloc.jularr.phone.grid.TitleGridView
import de.juloc.jularr.phone.search.genreName
import de.juloc.jularr.phone.ui.MessageState
import de.juloc.jularr.phone.ui.PhoneIcons
import de.juloc.jularr.phone.ui.phoneString

private enum class Sheet { FILTER, KIND }

/** The orders as the sheet offers them; the first one is where the list starts. */
private val Sorts = listOf(LibrarySort.ADDED, LibrarySort.RATING, LibrarySort.YEAR, LibrarySort.TITLE)

@Composable
private fun sortLabel(sort: LibrarySort): String = phoneString(
    when (sort) {
        LibrarySort.ADDED -> R.string.mobile_sort_added
        LibrarySort.TITLE -> R.string.mobile_sort_title
        LibrarySort.YEAR -> R.string.mobile_sort_newest
        LibrarySort.RATING -> R.string.mobile_rating
    },
)

@Composable
private fun seenLabel(seen: LibrarySeen): String = phoneString(
    when (seen) {
        LibrarySeen.ALL -> R.string.mobile_filter_all
        LibrarySeen.UNSEEN -> R.string.mobile_seen_unseen
        LibrarySeen.SEEN -> R.string.mobile_seen_seen
    },
)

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
    val words = (genres + query.genres.with + query.genres.without).distinct()
    val entries = sameGenres(words).map { same ->
        val word = same.first()
        val name = genreIdOfWord(word)?.let(::genreName)
        GenreEntry(if (name == null) word else phoneString(name), firstGenreIdOfWord(word), same)
    }
    val rows = genreRows(ordered(entries), query.genres) { onChoose(query.copy(genres = it)) }
    val seen = if (query.seen == LibrarySeen.ALL) {
        null
    } else {
        ActiveChip(seenLabel(query.seen), excluded = false) { onChoose(query.copy(seen = LibrarySeen.ALL)) }
    }
    val order = if (query.sort == Sorts.first()) {
        null
    } else {
        ActiveChip(phoneString(R.string.mobile_sort_first, sortLabel(query.sort)), excluded = false) {
            onChoose(query.copy(sort = Sorts.first()))
        }
    }
    val chips = genreChips(rows) + yearAndRatingChips(
        query.years, query.minimumRating,
        { onChoose(query.copy(years = it)) }, { onChoose(query.copy(minimumRating = it)) },
    ) + listOfNotNull(seen, order)
    val clear = { onChoose(query.reset()) }
    val title = phoneString(R.string.mobile_tab_library)
    Column(Modifier.fillMaxSize().statusBarsPadding()) {
        PageHead(title, query.type, { sheet = Sheet.KIND }) { FilterButton(chips.size, { sheet = Sheet.FILTER }) }
        ActiveLine(chips, clear)
        Spacer(Modifier.height(10.dp))
        val error = grid.error
        when {
            grid.cards.isEmpty() && error != null -> MessageState(
                phoneString(if (error == LoadError.NotAllowed) R.string.mobile_state_not_allowed else R.string.mobile_state_offline),
                icon = PhoneIcons.Offline,
                action = phoneString(R.string.mobile_state_retry).takeIf { error != LoadError.NotAllowed },
                onAction = onRetry,
            )
            grid.cards.isEmpty() && !grid.loading -> MessageState(
                phoneString(if (chips.isEmpty()) R.string.mobile_library_empty else R.string.mobile_search_nothing),
                icon = PhoneIcons.Library,
                action = phoneString(R.string.mobile_filter_clear).takeIf { chips.isNotEmpty() },
                onAction = clear,
            )
            else -> TitleGridView(
                grid.cards, scroll, grid.loading, grid.loadingMore, onMore, actions, tag = TagPlace.COUNT_ONLY,
            )
        }
    }
    val close = { sheet = null }
    when (sheet) {
        Sheet.FILTER -> FilterSheet(
            rows, query.years, { onChoose(query.copy(years = it)) },
            ratingPicks(query.minimumRating) { onChoose(query.copy(minimumRating = it)) },
            seen = listOf(LibrarySeen.ALL, LibrarySeen.SEEN, LibrarySeen.UNSEEN).map { choice ->
                Pick(seenLabel(choice), query.seen == choice) { onChoose(query.copy(seen = choice)) }
            },
            sorts = Sorts.map { sort -> Pick(sortLabel(sort), query.sort == sort) { onChoose(query.copy(sort = sort)) } },
            onReset = clear, onDismiss = close,
        )
        Sheet.KIND -> KindSheet(title, query.type, { onChoose(query.withType(it)) }, close)
        null -> Unit
    }
}
