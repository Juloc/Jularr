package de.juloc.jularr.phone.grid

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.grid.GridCells
import androidx.compose.foundation.lazy.grid.GridItemSpan
import androidx.compose.foundation.lazy.grid.LazyGridScope
import androidx.compose.foundation.lazy.grid.LazyGridState
import androidx.compose.foundation.lazy.grid.LazyVerticalGrid
import androidx.compose.foundation.lazy.grid.items
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.derivedStateOf
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.unit.Density
import androidx.compose.ui.unit.dp
import de.juloc.jularr.core.app.home.HomeCard
import de.juloc.jularr.core.app.media.TagPlace
import de.juloc.jularr.phone.ui.CardDimens
import de.juloc.jularr.phone.ui.CoverLook
import de.juloc.jularr.phone.ui.SeeCovers
import de.juloc.jularr.phone.ui.Phone
import de.juloc.jularr.phone.ui.PosterCard
import de.juloc.jularr.phone.ui.Spinner

private object GridDimens {
    val CellMin = 130.dp
    const val MIN_COLUMNS = 3
    const val PLACEHOLDERS = 9
    /** The next page is asked when this many cards are left below. */
    const val LOAD_AHEAD = 9
}

/** Three columns, more where the screen is wide. */
private object PosterColumns : GridCells {
    override fun Density.calculateCrossAxisCellSizes(availableSize: Int, spacing: Int): List<Int> {
        val count = maxOf(GridDimens.MIN_COLUMNS, (availableSize + spacing) / (GridDimens.CellMin.roundToPx() + spacing))
        val size = (availableSize - spacing * (count - 1)) / count
        return List(count) { size }
    }
}

/** A grid of posters that asks for the next page while scrolling. */
@Composable
internal fun TitleGridView(
    cards: List<HomeCard>,
    state: LazyGridState,
    loading: Boolean,
    loadingMore: Boolean,
    onMore: () -> Unit,
    actions: CardActions,
    modifier: Modifier = Modifier,
    header: (LazyGridScope.() -> Unit)? = null,
    tag: TagPlace = TagPlace.BOTH,
    heart: Boolean = true,
) {
    SeeCovers(remember(cards) { cards.map { it.fact } })
    val nearEnd by remember(state) {
        derivedStateOf {
            val last = state.layoutInfo.visibleItemsInfo.lastOrNull()?.index ?: 0
            last >= state.layoutInfo.totalItemsCount - GridDimens.LOAD_AHEAD
        }
    }
    LaunchedEffect(nearEnd, cards.size) { if (nearEnd && cards.isNotEmpty()) onMore() }

    LazyVerticalGrid(
        columns = PosterColumns,
        state = state,
        modifier = modifier.fillMaxSize(),
        contentPadding = PaddingValues(start = 16.dp, end = 16.dp, top = 6.dp, bottom = 16.dp),
        horizontalArrangement = Arrangement.spacedBy(10.dp),
        verticalArrangement = Arrangement.spacedBy(14.dp),
    ) {
        header?.invoke(this)
        if (loading && cards.isEmpty()) {
            items(GridDimens.PLACEHOLDERS) { Placeholder() }
        } else {
            items(cards, key = { it.key }) { card ->
                val subtitle = cardSubtitle(card)
                PosterCard(
                    card.title, card.imageUrl, card.mark,
                    onPlay = { actions.play(card) }, onDetails = { actions.details(card) },
                    onMenu = { actions.menu(card, subtitle) },
                    playsOnTap = card.inLibrary, size = null,
                    look = CoverLook(card.workId, tag, heart, card.units),
                )
            }
        }
        if (loadingMore) {
            item(span = { GridItemSpan(maxLineSpan) }, key = "more") {
                Box(Modifier.fillMaxWidth().padding(8.dp), contentAlignment = androidx.compose.ui.Alignment.Center) { Spinner() }
            }
        }
    }
}

@Composable
private fun Placeholder() {
    Column {
        Box(
            Modifier.fillMaxWidth().aspectRatio(CardDimens.GridRatio)
                .clip(RoundedCornerShape(CardDimens.Corner)).background(Phone.colors.high),
        )
        Box(Modifier.fillMaxWidth().height(CardDimens.OneLine))
    }
}
