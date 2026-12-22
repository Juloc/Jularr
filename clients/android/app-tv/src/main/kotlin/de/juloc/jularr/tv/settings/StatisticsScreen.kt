package de.juloc.jularr.tv.settings

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.runtime.withFrameNanos
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.tv.material3.MaterialTheme
import androidx.tv.material3.Text
import de.juloc.jularr.core.api.AppApiException
import de.juloc.jularr.core.api.catalog.TvCatalogV1Client
import de.juloc.jularr.core.api.tvlegacy.TvV1LegacyFeaturesClient
import de.juloc.jularr.core.api.tvlegacy.TvV1ProfileStatistics
import de.juloc.jularr.tv.R
import de.juloc.jularr.tv.TvLoadingCircle
import de.juloc.jularr.tv.TvPill
import de.juloc.jularr.tv.TvPillKind
import de.juloc.jularr.tv.TvPillTab
import de.juloc.jularr.tv.TvPosterCard
import de.juloc.jularr.tv.home.HomeDimens
import de.juloc.jularr.tv.search.SearchDimens
import de.juloc.jularr.tv.tvString
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.async
import kotlinx.coroutines.awaitAll
import kotlinx.coroutines.coroutineScope

/** The profile's totals for a week, month or year, and the titles watched the most. */
@Composable
internal fun TvStatisticsScreen(
    api: TvV1LegacyFeaturesClient,
    catalog: TvCatalogV1Client,
    serverOrigin: String,
    requestHeaders: Map<String, String>,
    onOpenWork: (Long) -> Unit,
    onUnauthorized: () -> Unit,
) {
    var range by remember(api) { mutableStateOf(StatisticsRange.MONTH) }
    var reload by remember(api) { mutableIntStateOf(0) }
    var statistics by remember(api) { mutableStateOf<TvV1ProfileStatistics?>(null) }
    var posters by remember(api) { mutableStateOf<Map<Long, String?>>(emptyMap()) }
    var failed by remember(api) { mutableStateOf(false) }
    val start = remember { FocusRequester() }

    LaunchedEffect(Unit) {
        withFrameNanos { }
        runCatching { start.requestFocus() }
    }
    LaunchedEffect(api, range, reload) {
        statistics = null
        try {
            val loaded = api.statistics(range.days)
            statistics = loaded
            failed = false
            // The statistics name titles only; their posters come from the catalog.
            posters = coroutineScope {
                loaded.topWorks.map { work ->
                    async {
                        work.workId to try {
                            catalog.work(work.workId).posterUrl
                        } catch (cancel: CancellationException) {
                            throw cancel
                        } catch (_: Exception) {
                            null
                        }
                    }
                }.awaitAll().toMap()
            }
        } catch (cancel: CancellationException) {
            throw cancel
        } catch (failure: AppApiException) {
            if (failure.statusCode == 401) onUnauthorized() else failed = true
        } catch (_: Exception) {
            failed = true
        }
    }

    val scheme = MaterialTheme.colorScheme
    Column(Modifier.fillMaxSize().background(scheme.background).padding(start = SearchDimens.Start)) {
        Text(
            tvString(R.string.tv_settings_statistics),
            color = scheme.onSurface,
            fontSize = SettingsDimens.TitleSize,
            fontWeight = FontWeight.SemiBold,
            modifier = Modifier.padding(top = SettingsDimens.TitleTop),
        )
        Row(Modifier.padding(top = SearchDimens.PillsTop), horizontalArrangement = Arrangement.spacedBy(HomeDimens.ChipGap)) {
            StatisticsRange.entries.forEach {
                TvPillTab(
                    tvString(it.label),
                    selected = range == it,
                    onClick = { range = it },
                    modifier = if (it == StatisticsRange.MONTH) Modifier.focusRequester(start) else Modifier,
                )
            }
        }
        val value = statistics
        when {
            failed -> {
                Text(tvString(R.string.tv_settings_statistics_failed), color = scheme.error, fontSize = SettingsDimens.Body)
                TvPill(tvString(R.string.tv_action_retry), { reload++ }, kind = TvPillKind.Button)
            }
            value == null -> TvLoadingCircle(scheme.onSurfaceVariant)
            else -> {
                Row(Modifier.padding(top = 15.dp), horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                    val (watched, hours) = watchedParts(value.watchedMs)
                    Tile(
                        tvString(if (hours) R.string.tv_settings_stats_hours else R.string.tv_settings_stats_minutes, watched),
                        tvString(R.string.tv_settings_stats_watched),
                    )
                    fun finished(type: Int) = value.completed.filter { it.mediaTypeId == type }.sumOf { it.count }.toString()
                    Tile(finished(SERIES_TYPE), tvString(R.string.tv_settings_stats_episodes))
                    Tile(finished(MOVIE_TYPE), tvString(R.string.tv_settings_stats_films))
                }
                if (value.topWorks.isNotEmpty()) {
                    Text(
                        tvString(R.string.tv_stats_most_watched),
                        color = scheme.onSurface,
                        fontSize = SettingsDimens.Heading,
                        fontWeight = FontWeight.Medium,
                        modifier = Modifier.padding(top = 18.dp, bottom = 9.dp),
                    )
                    LazyRow(
                        contentPadding = PaddingValues(end = SearchDimens.GridEnd),
                        horizontalArrangement = Arrangement.spacedBy(SearchDimens.CardGap),
                    ) {
                        items(value.topWorks, key = { it.workId }) { work ->
                            TvPosterCard(
                                title = work.title,
                                imageUrl = posters[work.workId],
                                serverOrigin = serverOrigin,
                                requestHeaders = requestHeaders,
                                onClick = { onOpenWork(work.workId) },
                                width = HomeDimens.PosterWidth,
                                caption = work.title,
                            )
                        }
                    }
                }
            }
        }
    }
}

@Composable
private fun Tile(value: String, label: String) {
    val scheme = MaterialTheme.colorScheme
    Column(
        Modifier.width(SettingsDimens.TileWidth).height(SettingsDimens.TileHeight).clip(RoundedCornerShape(12.dp))
            .background(scheme.onSurface.copy(alpha = 0.06f)).padding(14.dp),
    ) {
        Text(value, color = scheme.onSurface, fontSize = SettingsDimens.TileValue, fontWeight = FontWeight.Medium)
        Text(label, color = scheme.onSurfaceVariant, fontSize = SettingsDimens.Body)
    }
}

private val StatisticsRange.label: Int
    get() = when (this) {
        StatisticsRange.WEEK -> R.string.tv_settings_stats_week
        StatisticsRange.MONTH -> R.string.tv_settings_stats_month
        StatisticsRange.YEAR -> R.string.tv_settings_stats_year
    }
