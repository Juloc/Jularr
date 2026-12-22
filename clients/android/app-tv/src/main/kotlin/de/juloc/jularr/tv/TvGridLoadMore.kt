package de.juloc.jularr.tv

import androidx.compose.foundation.lazy.grid.LazyGridState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.snapshotFlow
import kotlinx.coroutines.flow.distinctUntilChanged

/** Asks for the next page while [lead] cards are still ahead, so the end of a grid is never a wall. */
@Composable
internal fun TvGridLoadMoreNearEnd(state: LazyGridState, onLoadMore: (() -> Unit)?, lead: Int = 8) {
    val load by rememberUpdatedState(onLoadMore)
    LaunchedEffect(state) {
        snapshotFlow {
            val info = state.layoutInfo
            info.totalItemsCount > 0 && (info.visibleItemsInfo.lastOrNull()?.index ?: 0) >= info.totalItemsCount - lead
        }.distinctUntilChanged().collect { nearEnd -> if (nearEnd) load?.invoke() }
    }
}
