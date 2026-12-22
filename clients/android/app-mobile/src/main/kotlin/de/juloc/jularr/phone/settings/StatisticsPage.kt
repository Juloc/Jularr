package de.juloc.jularr.phone.settings

import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.TextAutoSize
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import de.juloc.jularr.R
import de.juloc.jularr.core.app.settings.StatisticsRange
import de.juloc.jularr.core.app.settings.WatchNumbers
import de.juloc.jularr.phone.ui.Artwork
import de.juloc.jularr.phone.ui.CardDimens
import de.juloc.jularr.phone.ui.GroupLabel
import de.juloc.jularr.phone.ui.ListRow
import de.juloc.jularr.phone.ui.Phone
import de.juloc.jularr.phone.ui.PhoneCard
import de.juloc.jularr.phone.ui.PhoneIcons
import de.juloc.jularr.phone.ui.SegmentedChoice
import de.juloc.jularr.phone.ui.Spinner
import de.juloc.jularr.phone.ui.phoneString

private fun rangeName(range: StatisticsRange) = when (range) {
    StatisticsRange.WEEK -> R.string.mobile_statistics_week
    StatisticsRange.MONTH -> R.string.mobile_statistics_month
    StatisticsRange.YEAR -> R.string.mobile_statistics_year
}

/** The server keeps totals per range, not per day, so there is no chart by weekday. */
@Composable
internal fun StatisticsPage(model: StatisticsViewModel, onBack: () -> Unit, onTitle: (Long) -> Unit) {
    val state by model.state.collectAsState()
    LaunchedEffect(model) { model.show(state.range) }
    SettingsPage(phoneString(R.string.mobile_settings_statistics), onBack) {
        SegmentedChoice(
            StatisticsRange.entries.map { phoneString(rangeName(it)) },
            state.range.ordinal,
            { model.show(StatisticsRange.entries[it]) },
        )
        val numbers = state.numbers
        when {
            state.loading -> Box(Modifier.fillMaxWidth().height(100.dp), contentAlignment = Alignment.Center) {
                Spinner(size = 24.dp)
            }
            state.failed || numbers == null -> PhoneCard {
                ListRow(
                    phoneString(R.string.mobile_state_offline), { model.show(state.range) }, icon = PhoneIcons.Offline,
                    subtitle = phoneString(R.string.mobile_state_retry),
                )
            }
            else -> {
                Tiles(numbers)
                if (state.top.isNotEmpty()) {
                    GroupLabel(phoneString(R.string.mobile_statistics_top))
                    TopRow(state.top, onTitle)
                } else if (numbers.isEmpty) {
                    Text(phoneString(R.string.mobile_statistics_empty), color = Phone.colors.muted, fontSize = 14.5.sp)
                }
            }
        }
    }
}

@Composable
private fun Tiles(numbers: WatchNumbers) {
    Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(10.dp)) {
        val time = if (numbers.hours > 0) {
            phoneString(R.string.mobile_statistics_hours, numbers.hours, numbers.minutes)
        } else {
            phoneString(R.string.mobile_statistics_minutes, numbers.minutes)
        }
        Tile(time, phoneString(R.string.mobile_statistics_watched), Modifier.weight(1.5f))
        Tile(numbers.episodes.toString(), phoneString(R.string.mobile_statistics_episodes), Modifier.weight(1f))
        Tile(numbers.movies.toString(), phoneString(R.string.mobile_filter_movies), Modifier.weight(1f))
    }
}

@Composable
private fun Tile(value: String, label: String, modifier: Modifier) {
    Column(
        modifier.clip(RoundedCornerShape(16.dp)).background(Phone.colors.surface).padding(horizontal = 8.dp, vertical = 14.dp),
        horizontalAlignment = Alignment.CenterHorizontally,
    ) {
        // A long time ("12 Std. 45 Min.") gets smaller on a narrow phone instead of being cut.
        Text(
            value, fontWeight = FontWeight.Medium, maxLines = 1, softWrap = false,
            autoSize = TextAutoSize.StepBased(minFontSize = 12.sp, maxFontSize = 20.sp, stepSize = 0.5.sp),
        )
        Text(label, color = Phone.colors.muted, fontSize = 12.5.sp, maxLines = 1)
    }
}

@Composable
private fun TopRow(titles: List<TopTitle>, onTitle: (Long) -> Unit) {
    Row(Modifier.horizontalScroll(rememberScrollState()), horizontalArrangement = Arrangement.spacedBy(10.dp)) {
        titles.forEach { title ->
            Column(Modifier.width(CardDimens.Poster.width).clickable { onTitle(title.workId) }) {
                Artwork(
                    title.imageUrl, null,
                    Modifier.size(CardDimens.Poster).clip(RoundedCornerShape(CardDimens.Corner)),
                )
                Text(
                    title.title, fontSize = 14.sp, maxLines = 1, overflow = TextOverflow.Ellipsis,
                    modifier = Modifier.padding(top = 8.dp),
                )
            }
        }
    }
}
