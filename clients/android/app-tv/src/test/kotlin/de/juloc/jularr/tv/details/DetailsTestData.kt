package de.juloc.jularr.tv.details

import java.math.BigDecimal

internal fun episode(
    id: Long,
    season: Int = 1,
    number: Int = id.toInt(),
    asset: Long? = id + 1000,
    completed: Boolean = false,
    progress: Float? = null,
) = DetailsEpisode(id, season, BigDecimal(number), "Episode $id", null, 24, asset, progress, completed)

internal fun season(number: Int, vararg episodes: DetailsEpisode) = DetailsSeason(number, episodes.toList())

internal fun edition(asset: Long, height: Int? = null, audio: List<String> = emptyList(), size: Long = 1) =
    DetailsEdition(asset, height, audio, emptyList(), size)

internal fun head(kind: DetailsKind = DetailsKind.MOVIE, seemsAvailable: Boolean = true, requestable: Boolean = false, requested: Boolean = false) =
    DetailsHead(7, "Title", "About", null, 2026, 8.0, 100, kind, seemsAvailable, requestable, requested, false)
