package de.juloc.jularr.phone.grid

import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.RowScope
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import de.juloc.jularr.R
import de.juloc.jularr.core.app.media.ContentFilter
import de.juloc.jularr.phone.ui.Pill
import de.juloc.jularr.phone.ui.phoneString

/** A row of pills that scrolls sideways. */
@Composable
internal fun PillRow(modifier: Modifier = Modifier, content: @Composable RowScope.() -> Unit) {
    Row(
        modifier.fillMaxWidth().horizontalScroll(rememberScrollState()).padding(start = 16.dp, end = 16.dp, top = 6.dp),
        horizontalArrangement = Arrangement.spacedBy(2.dp),
        verticalAlignment = Alignment.CenterVertically,
        content = content,
    )
}

/** "Alle, Filme, Serien, Anime". */
@Composable
internal fun TypePills(selected: ContentFilter, onSelect: (ContentFilter) -> Unit) {
    ContentFilter.entries.forEach { type ->
        val label = when (type) {
            ContentFilter.ALL -> R.string.mobile_filter_all
            ContentFilter.MOVIES -> R.string.mobile_filter_movies
            ContentFilter.SERIES -> R.string.mobile_filter_series
            ContentFilter.ANIME -> R.string.mobile_filter_anime
        }
        Pill(phoneString(label), type == selected, { onSelect(type) })
    }
}
