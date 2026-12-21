package de.juloc.jularr.tv.home

import de.juloc.jularr.core.api.catalog.TvContinueItemV1
import de.juloc.jularr.core.api.catalog.TvDiscoverCatalogItemV1
import de.juloc.jularr.core.api.catalog.TvDiscoverItemV1
import de.juloc.jularr.core.api.catalog.TvDiscoverTasteShelfV1
import de.juloc.jularr.core.api.catalog.TvWorkCardV1
import de.juloc.jularr.tv.MEDIA_STATE_AVAILABLE
import de.juloc.jularr.tv.TvV1HomeVideoFeed
import de.juloc.jularr.tv.TvV1LegacyUiModels
import de.juloc.jularr.tv.tvV1HomeCatalogFocusKey
import java.math.BigDecimal

internal fun libraryCard(card: TvWorkCardV1): HomeCard? {
    if (!TvV1LegacyUiModels.isVideo(card.mediaTypeId)) return null
    return HomeCard(
        key = "anime:${card.id}",
        title = card.title,
        imageUrl = card.posterUrl,
        backdropUrl = null,
        overview = null,
        year = card.releaseYear,
        rating = card.rating,
        format = HomeFormat.of(card.mediaTypeId, card.mediaSubtypeId),
        inLibrary = true,
        target = HomeTarget.Work(card.id),
        audioLanguages = card.audioLanguages,
        subtitleLanguages = card.subtitleLanguages,
    )
}

internal fun continueCard(item: TvContinueItemV1): HomeCard {
    val remaining = item.durationMs?.takeIf { it > item.positionMs }?.let { (it - item.positionMs) / MS_PER_MINUTE }
    return HomeCard(
        key = "v1continue:${item.mediaAssetId}",
        title = item.title,
        imageUrl = item.posterUrl,
        backdropUrl = null,
        overview = null,
        year = item.releaseYear,
        rating = null,
        format = HomeFormat.of(item.mediaTypeId, item.mediaSubtypeId),
        inLibrary = true,
        target = HomeTarget.Resume(item.workId, item.mediaAssetId, item.title),
        progress = item.durationMs?.takeIf { it > 0 }?.let { (item.positionMs.toFloat() / it).coerceIn(0f, 1f) },
        resume = HomeResume(item.parentUnitNumber?.plain(), item.unitNumber?.plain(), remaining?.takeIf { it > 0 }),
    )
}

internal fun discoverCard(key: String, item: TvDiscoverItemV1, format: HomeFormat) = HomeCard(
    key = key,
    title = item.title,
    imageUrl = item.posterUrl ?: item.backdropUrl,
    backdropUrl = item.backdropUrl,
    overview = item.overview,
    year = item.releaseYear,
    rating = item.rating,
    format = format,
    inLibrary = item.mediaStateTypeId == MEDIA_STATE_AVAILABLE,
    target = HomeTarget.Work(item.workId),
)

internal fun catalogCard(key: String, item: TvDiscoverCatalogItemV1, format: HomeFormat) = HomeCard(
    key = key,
    title = item.title,
    imageUrl = item.posterUrl,
    backdropUrl = null,
    overview = null,
    year = item.releaseYear,
    rating = item.rating,
    format = format,
    inLibrary = item.mediaStateTypeId == MEDIA_STATE_AVAILABLE,
    target = HomeTarget.Work(item.workId, item.seasonNumber),
)

internal fun feedOf(feed: TvV1HomeVideoFeed): HomeFeed {
    val format = HomeFormat.of(feed.mediaTypeId, feed.mediaSubtypeId)
    val cards = if (feed.isCatalog) feed.catalogItems.map { catalogCard(tvV1HomeCatalogFocusKey(feed, it), it, format) }
    else feed.items.map { discoverCard("discover:${feed.key}:${it.mediaTypeId}:${it.workId}", it, format) }
    return HomeFeed(feed.key, feed.scopeSlug, feed.feedTypeId, format, cards)
}

/** The profile's "for you" part of one type; anime come as catalog entries, and films and series are one kind there. */
internal fun tasteOf(shelf: TvDiscoverTasteShelfV1): HomeTasteShelf {
    val prefix = "taste:${shelf.scopeSlug}"
    val items = shelf.items.map { discoverCard("$prefix:${it.mediaTypeId}:${it.workId}", it, HomeFormat.of(it.mediaTypeId, null)) }
    val catalog = shelf.catalogItems.map { catalogCard("$prefix:${it.namespace}:${it.externalId}", it, HomeFormat.ANIME) }
    return HomeTasteShelf(shelf.scopeSlug, items + catalog)
}

private fun BigDecimal.plain(): String = stripTrailingZeros().toPlainString()

private const val MS_PER_MINUTE = 60_000L
