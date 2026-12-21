package de.juloc.jularr.tv.home

import de.juloc.jularr.core.api.catalog.TvContinueItemV1
import de.juloc.jularr.core.api.catalog.TvWorkCardV1
import java.math.BigDecimal

internal fun cardOf(id: Long, format: HomeFormat = HomeFormat.SERIES, title: String = "Title $id") = HomeCard(
    key = "anime:$id",
    title = title,
    imageUrl = "/poster/$id",
    format = format,
    spotlight = HomeSpotlight(title, "/backdrop/$id", listOf(HomeFact.Text("2026")), null),
    target = HomeTarget.Work(id),
)

internal fun continueCardOf(assetId: Long, format: HomeFormat = HomeFormat.SERIES) = cardOf(assetId, format).copy(
    key = "v1continue:$assetId",
    progress = 0.5f,
    target = HomeTarget.Resume(assetId, assetId + 1000, "Episode $assetId"),
)

internal fun feedOf(scope: String, feed: Int, format: HomeFormat, vararg ids: Long) = HomeFeed(
    key = "$scope:$feed",
    scopeSlug = scope,
    feedTypeId = feed,
    format = format,
    cards = ids.map { cardOf(it, format).copy(key = "discover:$scope:$feed:$it") },
)

internal fun workCard(id: Long, mediaType: Int = 2, subtype: Int? = null) = TvWorkCardV1(
    id = id, mediaTypeId = mediaType, mediaSubtypeId = subtype,
    title = "Work $id", releaseYear = 2026, posterUrl = "/poster/$id",
    rating = null, mediaStateTypeId = 1, isWatchlisted = false,
    availabilityStateId = 2, availableUnits = 1, monitoredUnits = 1,
    audioLanguages = emptyList(), subtitleLanguages = emptyList(),
    progressStateId = 1, progressPercent = 0,
)

internal fun continueItem(
    assetId: Long, mediaType: Int = 2, subtype: Int? = null, assetType: Int = 1,
) = TvContinueItemV1(
    workId = assetId + 1, mediaAssetId = assetId, mediaAssetTypeId = assetType,
    mediaTypeId = mediaType, mediaSubtypeId = subtype, title = "Episode $assetId",
    releaseYear = 2026, posterUrl = null, workUnitTypeId = 2,
    unitNumber = BigDecimal("3.0"), parentUnitNumber = BigDecimal.ONE,
    positionMs = 600_000, durationMs = 1_800_000, progression = null,
)

internal val serverLayout = HomeLayout.Server(
    listOf(
        HomeServerRow("continue", "Weiterschauen", null, null),
        HomeServerRow("discover", "Trends", "movies", 1),
        HomeServerRow("recent", "Neu", null, null),
        HomeServerRow("series", "Serien", null, null),
        HomeServerRow("movies", "Filme", null, null),
    ),
)
