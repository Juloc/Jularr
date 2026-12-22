package de.juloc.jularr.phone.home

import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.material3.minimumInteractiveComponentSize
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import de.juloc.jularr.R
import de.juloc.jularr.core.app.media.ContentFilter
import de.juloc.jularr.phone.ui.Avatar
import de.juloc.jularr.phone.ui.Pill
import de.juloc.jularr.phone.ui.accountColor
import de.juloc.jularr.phone.ui.phoneString

/** Start: for now the filter pills and the account circle; the rows are a later step. */
@Composable
internal fun HomeScreen(letter: String, colorIndex: Int, onAccount: () -> Unit) {
    var filter by rememberSaveable { mutableStateOf(ContentFilter.ALL) }
    val settings = phoneString(R.string.mobile_settings_title)
    Box(Modifier.fillMaxSize()) {
        Row(
            Modifier.fillMaxWidth().statusBarsPadding().padding(horizontal = 16.dp),
            horizontalArrangement = Arrangement.spacedBy(2.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            ContentFilter.entries.forEach { entry ->
                val label = when (entry) {
                    ContentFilter.ALL -> R.string.mobile_filter_all
                    ContentFilter.MOVIES -> R.string.mobile_filter_movies
                    ContentFilter.SERIES -> R.string.mobile_filter_series
                    ContentFilter.ANIME -> R.string.mobile_filter_anime
                }
                Pill(phoneString(label), filter == entry, { filter = entry })
            }
            Spacer(Modifier.weight(1f))
            Box(
                Modifier.minimumInteractiveComponentSize().clickable(onClick = onAccount)
                    .semantics { contentDescription = settings },
                contentAlignment = Alignment.CenterEnd,
            ) {
                Avatar(letter, accountColor(colorIndex), 34.dp, 15.sp)
            }
        }
    }
}
