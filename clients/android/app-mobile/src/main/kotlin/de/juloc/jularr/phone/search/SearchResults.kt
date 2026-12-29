package de.juloc.jularr.phone.search

import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyListState
import androidx.compose.foundation.lazy.grid.GridItemSpan
import androidx.compose.foundation.lazy.grid.LazyGridState
import androidx.compose.foundation.lazy.items
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.derivedStateOf
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import de.juloc.jularr.R
import de.juloc.jularr.core.app.grid.GridState
import de.juloc.jularr.core.app.media.TagPlace
import de.juloc.jularr.phone.grid.CardActions
import de.juloc.jularr.phone.grid.TitleGridView
import de.juloc.jularr.phone.grid.cardSubtitle
import de.juloc.jularr.phone.ui.CoverLook
import de.juloc.jularr.phone.ui.CoverRow
import de.juloc.jularr.phone.ui.SeeCovers
import de.juloc.jularr.phone.ui.ListRow
import de.juloc.jularr.phone.ui.PhoneIcons
import de.juloc.jularr.phone.ui.phoneString

private const val LOAD_AHEAD = 6

/** The popular titles before a search; the viewer's own when no catalog outside answers. */
@Composable
internal fun PopularGrid(
    grid: GridState,
    scroll: LazyGridState,
    onlyOwn: Boolean,
    filtered: Boolean,
    actions: CardActions,
    onMore: () -> Unit,
) {
    val heading = phoneString(
        when {
            onlyOwn -> R.string.mobile_search_own
            filtered -> R.string.mobile_search_hits
            else -> R.string.mobile_search_popular
        },
    )
    TitleGridView(grid.cards, scroll, grid.loading, grid.loadingMore, onMore, actions, header = {
        item(span = { GridItemSpan(maxLineSpan) }, key = "heading") {
            Text(heading, fontSize = 17.sp, fontWeight = FontWeight.Medium, modifier = Modifier.padding(top = 6.dp))
        }
    })
}

/** The hits of a search. */
@Composable
internal fun ResultList(grid: GridState, scroll: LazyListState, actions: CardActions, onMore: () -> Unit) {
    val nearEnd by remember(scroll) {
        derivedStateOf {
            val last = scroll.layoutInfo.visibleItemsInfo.lastOrNull()?.index ?: 0
            last >= scroll.layoutInfo.totalItemsCount - LOAD_AHEAD
        }
    }
    LaunchedEffect(nearEnd, grid.cards.size) { if (nearEnd && grid.cards.isNotEmpty()) onMore() }
    SeeCovers(remember(grid.cards) { grid.cards.map { it.fact } })
    LazyColumn(Modifier.fillMaxSize(), scroll) {
        items(grid.cards, key = { it.key }) { card ->
            val subtitle = cardSubtitle(card)
            CoverRow(
                card.title, subtitle, card.imageUrl, card.mark,
                onPlay = { actions.play(card) }, onDetails = { actions.details(card) },
                onMenu = { actions.menu(card, subtitle) }, playsOnTap = card.inLibrary,
                look = CoverLook(card.workId, TagPlace.BOTH, units = card.units),
            )
        }
    }
}

@Composable
internal fun RecentList(recent: List<String>, onChoose: (String) -> Unit) {
    LazyColumn(Modifier.fillMaxSize()) {
        items(recent, key = { it }) { ListRow(it, { onChoose(it) }, icon = PhoneIcons.Search) }
    }
}
