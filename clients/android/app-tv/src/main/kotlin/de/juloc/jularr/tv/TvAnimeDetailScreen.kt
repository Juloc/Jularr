package de.juloc.jularr.tv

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
