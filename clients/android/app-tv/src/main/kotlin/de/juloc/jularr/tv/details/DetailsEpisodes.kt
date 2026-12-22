package de.juloc.jularr.tv.details

import androidx.compose.foundation.ExperimentalFoundationApi
import androidx.compose.foundation.gestures.LocalBringIntoViewSpec
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.remember
import androidx.compose.ui.Modifier
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.focus.focusRestorer
import androidx.compose.ui.unit.dp
import de.juloc.jularr.tv.R
import de.juloc.jularr.tv.TvCardMark
import de.juloc.jularr.tv.TvPillTab
import de.juloc.jularr.tv.TvWideCard
import de.juloc.jularr.tv.home.HomeDimens
import de.juloc.jularr.tv.home.rememberPinToStart
import de.juloc.jularr.tv.tvString

/** What the viewer sees of the series: season pills and the episodes of the shown season as wide cards. */
internal class DetailsEpisodeActions(
    val onSeason: (Int) -> Unit,
    val onPlay: (DetailsEpisode) -> Unit,
    val onFocused: (String) -> Unit,
    val onRestored: () -> Unit,
)

internal fun seasonLabelRes(number: Int) = if (number == 0) R.string.tv_anime_specials else R.string.tv_anime_season_header

/**
 * One row of season pills (with a single season, its name as a title instead) and one row of episodes. The season of the next
 * episode is shown and its card scrolled into view; the remote is not moved there. Changing the season changes only the cards.
 */
@OptIn(ExperimentalFoundationApi::class)
@Composable
internal fun DetailsEpisodesSection(
    state: DetailsState,
    seasons: List<DetailsSeason>,
    restoreKey: String?,
    serverOrigin: String,
    requestHeaders: Map<String, String>,
    actions: DetailsEpisodeActions,
) {
    val next = (state.play as? DetailsPlay.Episode)?.episode
    val shown = shownSeason(seasons, state.chosenSeason, next) ?: return
    val episodes = remember(seasons, shown) { seasons.firstOrNull { it.number == shown }?.episodes.orEmpty().sortedBy { it.number } }
    if (seasons.size > 1) {
        val ordered = remember(seasons) { seasons.sortedWith(compareBy({ it.number == 0 }, { it.number })) }
        val pills = rememberLazyListState(ordered.indexOfFirst { it.number == shown }.coerceAtLeast(0))
        val shownPill = remember { FocusRequester() }
        LazyRow(
            state = pills,
            modifier = Modifier.padding(bottom = DetailsDimens.SeasonPillsGap).focusRestorer(shownPill),
            horizontalArrangement = Arrangement.spacedBy(HomeDimens.ChipGap),
            contentPadding = PaddingValues(start = DetailsDimens.Start, end = DetailsDimens.End),
        ) {
            itemsIndexed(ordered, key = { _, season -> season.number }) { _, season ->
                val key = "season:${season.number}"
                val label = if (season.number == 0) tvString(R.string.tv_anime_specials) else tvString(R.string.tv_anime_season_header, season.number)
                TvPillTab(label, season.number == shown, { actions.onSeason(season.number) }, if (season.number == shown) Modifier.focusRequester(shownPill) else Modifier, onFocused = { actions.onFocused(key) })
            }
        }
    } else {
        RowTitle(tvString(seasonLabelRes(shown), shown))
    }
    // A new row state per season, so the cards of another season start at their first or at the next episode.
    androidx.compose.runtime.key(shown) {
        val start = if (next?.season == shown) episodes.indexOfFirst { it.id == next.id }.coerceAtLeast(0) else 0
        val rowState = rememberLazyListState(initialFirstVisibleItemIndex = start)
        val restoreIndex = episodes.indexOfFirst { "episode:${it.id}" == restoreKey }
        val startRequester = remember { FocusRequester() }
        val restoreRequester = remember(restoreIndex) { if (restoreIndex >= 0 && restoreIndex != start) FocusRequester() else startRequester }
        RestoreOnce(restoreIndex, rowState, restoreRequester, actions.onRestored)
        CompositionLocalProvider(LocalBringIntoViewSpec provides rememberPinToStart(DetailsDimens.Start)) {
            LazyRow(
                state = rowState,
                // Entering the row goes to the card being brought back, if any; a fallback to the first card would win over it.
                modifier = Modifier.focusRestorer(restoreRequester),
                horizontalArrangement = Arrangement.spacedBy(HomeDimens.CardGap),
                contentPadding = PaddingValues(start = DetailsDimens.Start, end = DetailsDimens.End, top = if (seasons.size > 1) 0.dp else HomeDimens.RowTitleGap),
            ) {
                itemsIndexed(episodes, key = { _, episode -> episode.id }, contentType = { _, _ -> "episode" }) { index, episode ->
                    EpisodeCard(
                        episode, serverOrigin, requestHeaders, actions,
                        when (index) {
                            start -> startRequester
                            restoreIndex -> restoreRequester
                            else -> null
                        },
                    )
                }
            }
        }
    }
}

@Composable
private fun EpisodeCard(episode: DetailsEpisode, serverOrigin: String, requestHeaders: Map<String, String>, actions: DetailsEpisodeActions, requester: FocusRequester?) {
    val number = episode.number.stripTrailingZeros().toPlainString()
    val name = episode.title ?: tvString(R.string.tv_details_episode, number)
    TvWideCard(
        title = name,
        imageUrl = episode.imageUrl,
        serverOrigin = serverOrigin,
        requestHeaders = requestHeaders,
        onClick = { actions.onPlay(episode) },
        progress = episode.progress,
        focusRequester = requester,
        onFocused = { actions.onFocused("episode:${episode.id}") },
        width = HomeDimens.WideWidth,
        captionTitle = "$number. $name",
        captionLine = episode.runtimeMinutes?.let { tvString(R.string.tv_details_minutes, it) },
        mark = if (episode.available) TvCardMark.None else TvCardMark.Download,
    )
}
