package de.juloc.jularr.tv

import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Bookmark
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material.icons.outlined.BookmarkBorder
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.runtime.withFrameNanos
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.tv.material3.Button
import androidx.tv.material3.Icon
import androidx.tv.material3.MaterialTheme
import androidx.tv.material3.Text
import de.juloc.jularr.core.api.catalog.TvWorkEpisodeV1
import de.juloc.jularr.core.model.AnimeDetail
import de.juloc.jularr.core.model.ContinueWatchingItem
import de.juloc.jularr.core.model.EpisodeSummary

internal fun currentAnimeResume(
    anime: AnimeDetail,
    items: List<ContinueWatchingItem>,
): ContinueWatchingItem? =
    items.filter { entry ->
        entry.animeId == anime.id &&
            entry.percent in 1..99 &&
            entry.resumePositionMs > 0L &&
            anime.seasons.any { season ->
                season.episodes.any { it.id == entry.episodeId && it.hasMedia }
            }
    }.maxByOrNull { it.updatedAtUtc }

internal fun firstTvPlayableEpisode(anime: AnimeDetail): EpisodeSummary? =
    anime.seasons.sortedWith(compareBy({ it.number == 0 }, { it.number }))
        .asSequence()
        .flatMap { it.episodes.sortedBy(EpisodeSummary::number).asSequence() }
        .firstOrNull(EpisodeSummary::hasMedia)

@Composable
fun TvAnimeScreen(
    anime: AnimeDetail,
    continueWatching: List<ContinueWatchingItem>,
    focusMemory: TvFocusMemory,
    serverOrigin: String,
    requestHeaders: Map<String, String>,
    onEpisode: (EpisodeSummary) -> Unit,
    onPlayEpisode: (EpisodeSummary) -> Unit,
    onBack: () -> Unit,
    onPlayMovie: (() -> Unit)? = null,
    isWatchlisted: Boolean = false,
    onToggleWatchlist: (() -> Unit)? = null,
    onOpenCredits: (() -> Unit)? = null,
    specialEpisodes: List<TvWorkEpisodeV1> = emptyList(),
    onPlaySpecialEpisode: (TvWorkEpisodeV1) -> Unit = {},
    initialSeason: Int? = null,
    requestContent: (@Composable () -> Unit)? = null,
) {
    val heroFocus = remember(anime.id) { FocusRequester() }
    val chapters = anime.seasons.sortedBy { it.number }
    var selectedSeason by remember(anime.id) {
        mutableStateOf(
            initialSeason?.takeIf { value -> chapters.any { it.number == value } }
                ?: focusMemory.recall("anime-season:${anime.id}")?.toIntOrNull()
                ?.takeIf { value -> chapters.any { it.number == value } }
                ?: chapters.firstOrNull { it.number > 0 }?.number
                ?: chapters.firstOrNull()?.number,
        )
    }
    val episodes = chapters.firstOrNull { it.number == selectedSeason }?.episodes
        ?.sortedBy { it.number }.orEmpty()
    val firstPlayable = remember(anime) { firstTvPlayableEpisode(anime) }
    val resume = remember(anime, continueWatching) { currentAnimeResume(anime, continueWatching) }
    val resumeEpisode = chapters.asSequence()
        .flatMap { it.episodes.asSequence() }
        .firstOrNull { it.id == resume?.episodeId }
    val activeEpisode = resumeEpisode ?: firstPlayable
    val restoredEpisode = remember(anime.id) { focusMemory.recall("anime:${anime.id}") }
    val listState = rememberLazyListState()
    var restoreConsumed by remember(anime.id) { mutableStateOf(false) }
    LaunchedEffect(anime.id) {
        if (episodes.any { restoredEpisode == "episode:${it.id}" }) return@LaunchedEffect
        repeat(10) {
            withFrameNanos { }
            if (runCatching { heroFocus.requestFocus() }.isSuccess) return@LaunchedEffect
        }
    }

    Box(Modifier.fillMaxSize().background(MaterialTheme.colorScheme.background)) {
        TvBackdrop(anime.bannerImageUrl ?: anime.coverImageUrl, serverOrigin, requestHeaders)
        LazyColumn(
            state = listState,
            modifier = Modifier.fillMaxSize(),
            contentPadding = PaddingValues(start = 56.dp, end = 56.dp, top = 72.dp, bottom = 96.dp),
            verticalArrangement = Arrangement.spacedBy(6.dp),
        ) {
            item(key = "hero") {
                Column(Modifier.fillMaxWidth(0.55f).padding(bottom = 28.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
                    Text(
                        anime.title,
                        style = MaterialTheme.typography.displayMedium,
                        color = MaterialTheme.colorScheme.onSurface,
                        maxLines = 2,
                        overflow = TextOverflow.Ellipsis,
                    )
                    val facts = listOfNotNull(
                        anime.seasonYear?.toString(),
                        chapters.count { it.number > 0 }.takeIf { it > 0 }?.let { stringResource(R.string.tv_anime_seasons_count, it) },
                        anime.nativeTitle?.takeIf { it.isNotBlank() && it != anime.title },
                    )
                    if (facts.isNotEmpty()) {
                        Row(horizontalArrangement = Arrangement.spacedBy(18.dp)) {
                            facts.forEach { Text(it, style = MaterialTheme.typography.titleSmall, color = MaterialTheme.colorScheme.onSurfaceVariant) }
                        }
                    }
                    anime.description?.takeIf { it.isNotBlank() }?.let {
                        Text(
                            it,
                            color = MaterialTheme.colorScheme.onSurface.copy(alpha = 0.85f),
                            style = MaterialTheme.typography.bodyLarge,
                            maxLines = 4,
                            overflow = TextOverflow.Ellipsis,
                        )
                    }
                    Row(
                        modifier = Modifier.padding(top = 8.dp),
                        horizontalArrangement = Arrangement.spacedBy(12.dp),
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        val play: (() -> Unit)? = activeEpisode?.let { { onPlayEpisode(it) } } ?: onPlayMovie
                        if (play != null) {
                            Button(onClick = play, modifier = Modifier.focusRequester(heroFocus)) {
                                Icon(Icons.Filled.PlayArrow, contentDescription = null)
                                Text(
                                    " " + stringResource(if (resume != null) R.string.tv_anime_continue else R.string.tv_anime_play),
                                    style = MaterialTheme.typography.titleMedium,
                                )
                            }
                        }
                        if (onToggleWatchlist != null) {
                            Button(
                                onClick = onToggleWatchlist,
                                modifier = if (play == null) Modifier.focusRequester(heroFocus) else Modifier,
                            ) {
                                Icon(if (isWatchlisted) Icons.Filled.Bookmark else Icons.Outlined.BookmarkBorder, contentDescription = null)
                                Text(" " + if (isWatchlisted) "In Favoriten" else "Favorit")
                            }
                        }
                        if (onOpenCredits != null) {
                            Button(onClick = onOpenCredits) { Text("Mitwirkende") }
                        }
                    }
                    resume?.let {
                        Text(
                            stringResource(R.string.tv_anime_resume_info, it.seasonNumber, it.episodeNumber, it.percent),
                            style = MaterialTheme.typography.bodyMedium,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                    }
                }
            }

            if (requestContent != null) {
                item(key = "request") { requestContent() }
            }

            if (chapters.size > 1) {
                item(key = "seasons") {
                    LazyRow(
                        horizontalArrangement = Arrangement.spacedBy(8.dp),
                        contentPadding = PaddingValues(vertical = 6.dp),
                    ) {
                        items(chapters, key = { it.number }) { season ->
                            TvPillTab(
                                text = if (season.number == 0) stringResource(R.string.tv_anime_specials)
                                else stringResource(R.string.tv_anime_season_header, season.number),
                                selected = season.number == selectedSeason,
                                onClick = {
                                    selectedSeason = season.number
                                    focusMemory.remember("anime-season:${anime.id}", season.number.toString())
                                },
                            )
                        }
                    }
                }
            }
            if (chapters.isNotEmpty() && episodes.isEmpty()) {
                item { Text(stringResource(R.string.tv_anime_no_episodes), color = MaterialTheme.colorScheme.onSurfaceVariant) }
            }
            items(episodes, key = { it.id }) { episode ->
                val focusRequester = remember(episode.id) { FocusRequester() }
                TvEpisodeRow(
                    number = episode.number.toString(),
                    title = episode.title,
                    available = episode.hasMedia,
                    progress = continueWatching.firstOrNull {
                        it.animeId == anime.id && it.episodeId == episode.id && it.percent in 1..99
                    }?.percent,
                    modifier = Modifier.focusRequester(focusRequester),
                    onFocused = { focusMemory.remember("anime:${anime.id}", "episode:${episode.id}") },
                    // A playable episode starts right away, like streaming apps; others open their page.
                    onClick = { if (episode.hasMedia) onPlayEpisode(episode) else onEpisode(episode) },
                )
                LaunchedEffect(restoredEpisode, episode.id) {
                    if (!restoreConsumed && restoredEpisode == "episode:${episode.id}") {
                        withFrameNanos { }
                        runCatching { focusRequester.requestFocus() }
                        restoreConsumed = true
                    }
                }
            }
            // Real WorkUnit episode numbers may contain decimals (for example 2.5).
            // Keep them as BigDecimal instead of fabricating an integer EpisodeSummary.
            val specials = specialEpisodes.filter { it.seasonNumber == selectedSeason }
            items(specials, key = { "special:${it.id}" }) { episode ->
                val asset = episode.playableMediaAssetId()
                TvEpisodeRow(
                    number = episode.number.stripTrailingZeros().toPlainString(),
                    title = episode.title ?: "Sonderfolge",
                    available = asset != null,
                    progress = null,
                    onClick = { if (asset != null) onPlaySpecialEpisode(episode) },
                )
            }
        }
    }
}

/** One episode as a quiet row: its number, its title and whether it can play; bright while focused. */
@Composable
private fun TvEpisodeRow(
    number: String,
    title: String,
    available: Boolean,
    progress: Int?,
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
    onFocused: () -> Unit = {},
) {
    val scheme = MaterialTheme.colorScheme
    var focused by remember { mutableStateOf(false) }
    val content = when {
        focused -> scheme.inverseOnSurface
        available -> scheme.onSurface
        else -> scheme.onSurfaceVariant.copy(alpha = 0.6f)
    }
    Row(
        modifier = modifier
            .fillMaxWidth(0.62f)
            .reportFocus {
                focused = it
                if (it) onFocused()
            }
            .clip(RoundedCornerShape(12.dp))
            .background(if (focused) scheme.inverseSurface else Color.Transparent)
            .clickable(interactionSource = null, indication = null, onClick = onClick)
            .padding(horizontal = 16.dp, vertical = 12.dp),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(20.dp),
    ) {
        Text(number, style = MaterialTheme.typography.titleLarge, color = content.copy(alpha = 0.7f), modifier = Modifier.width(40.dp))
        Text(title, style = MaterialTheme.typography.titleMedium, color = content, maxLines = 1,
            overflow = TextOverflow.Ellipsis, modifier = Modifier.weight(1f))
        when {
            !available -> Text(stringResource(R.string.tv_episode_status_media_unavailable),
                style = MaterialTheme.typography.labelMedium, color = content)
            progress != null -> Text("$progress %", style = MaterialTheme.typography.labelMedium, color = content)
        }
    }
}
