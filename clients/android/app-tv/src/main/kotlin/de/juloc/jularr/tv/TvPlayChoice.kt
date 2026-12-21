package de.juloc.jularr.tv

import de.juloc.jularr.core.api.catalog.TvWorkAvailabilityV1

/** What "play" means for a title: the same choice on the detail page and on Home. */
internal sealed interface TvPlayChoice {
    /** The first playable episode of a series. */
    data class Episode(val episodeId: String, val mediaAssetId: Long?) : TvPlayChoice

    /** The film's only file. */
    data class Movie(val mediaAssetId: Long) : TvPlayChoice

    /** A film with several files: the viewer picks one. */
    data object Editions : TvPlayChoice

    /** Nothing to play yet. */
    data object None : TvPlayChoice
}

internal fun tvMovieChoice(assets: List<TvWorkAvailabilityV1>, hasMore: Boolean): TvPlayChoice = when {
    assets.size == 1 && !hasMore -> TvPlayChoice.Movie(assets.single().id)
    assets.isNotEmpty() || hasMore -> TvPlayChoice.Editions
    else -> TvPlayChoice.None
}

internal fun tvPlayChoice(work: TvV1ClientFlow.Work): TvPlayChoice {
    val episode = work.detail?.let(::firstTvPlayableEpisode)
    return if (episode != null) TvPlayChoice.Episode(episode.id, work.assetByUnit[episode.id])
    else tvMovieChoice(work.availableMovieAssets, work.hasMoreMovieAssets)
}
