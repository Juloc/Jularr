package de.juloc.jularr.tv.home

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Row
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import de.juloc.jularr.tv.TvContentFilter
import de.juloc.jularr.tv.TvPillTab
import de.juloc.jularr.tv.tvString

private val Filters = listOf(TvContentFilter.ALL, TvContentFilter.MOVIES, TvContentFilter.SERIES, TvContentFilter.ANIME)

/** The quick filters: Home shows everything, or one type. */
@Composable
internal fun HomeFilterBar(
    selected: TvContentFilter,
    onSelect: (TvContentFilter) -> Unit,
    onFocused: () -> Unit,
    modifier: Modifier = Modifier,
) {
    Row(modifier, horizontalArrangement = Arrangement.spacedBy(HomeDimens.ChipGap), verticalAlignment = Alignment.CenterVertically) {
        Filters.forEach { filter ->
            TvPillTab(tvString(filter.labelRes), selected = filter == selected, onClick = { onSelect(filter) }, onFocused = onFocused)
        }
    }
}
