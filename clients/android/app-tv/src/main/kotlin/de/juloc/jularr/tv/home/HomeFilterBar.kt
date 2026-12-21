package de.juloc.jularr.tv.home

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.width
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.tv.material3.MaterialTheme
import de.juloc.jularr.tv.R
import de.juloc.jularr.tv.TvContentFilter
import de.juloc.jularr.tv.TvPillTab
import de.juloc.jularr.tv.tvString

private val Filters = listOf(TvContentFilter.ALL, TvContentFilter.MOVIES, TvContentFilter.SERIES, TvContentFilter.ANIME)
private const val DIVIDER_ALPHA = 0.17f

/** The quick filters: a type, and "only my library" as a toggle next to it; both apply together. */
@Composable
internal fun HomeFilterBar(
    selected: TvContentFilter,
    libraryOnly: Boolean,
    onSelect: (TvContentFilter) -> Unit,
    onLibraryOnly: (Boolean) -> Unit,
    onFocused: () -> Unit,
    modifier: Modifier = Modifier,
) {
    Row(modifier, horizontalArrangement = Arrangement.spacedBy(HomeDimens.ChipGap), verticalAlignment = Alignment.CenterVertically) {
        Filters.forEach { filter ->
            TvPillTab(tvString(filter.labelRes), selected = filter == selected, onClick = { onSelect(filter) }, onFocused = onFocused)
        }
        Box(
            Modifier.width(HomeDimens.ChipDividerWidth).height(HomeDimens.ChipDividerHeight)
                .background(MaterialTheme.colorScheme.onSurface.copy(alpha = DIVIDER_ALPHA)),
        )
        TvPillTab(
            tvString(R.string.tv_home_filter_library_only),
            selected = libraryOnly,
            onClick = { onLibraryOnly(!libraryOnly) },
            onFocused = onFocused,
        )
    }
}
