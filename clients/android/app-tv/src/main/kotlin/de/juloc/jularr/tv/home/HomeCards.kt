package de.juloc.jularr.tv.home

import de.juloc.jularr.core.api.catalog.TvContinueItemV1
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
        format = HomeFormat.of(card.mediaTypeId, card.mediaSubtypeId),
        spotlight = HomeSpotlight(
            title = card.title,
            imageUrl = card.posterUrl,
            facts = listOfNotNull(card.releaseYear?.let { HomeFact.Text(it.toString()) }),
            overview = null,
        ),
        target = HomeTarget.Work(card.id),
    )
}

internal fun continueCard(item: TvContinueItemV1): HomeCard {
    val remaining = item.durationMs?.takeIf { it > item.positionMs }?.let { (it - item.positionMs) / 60_000 }
    return HomeCard(
        key = "v1continue:${item.mediaAssetId}",
        title = item.title,
        imageUrl = item.posterUrl,
        format = HomeFormat.of(item.mediaTypeId, item.mediaSubtypeId),
        spotlight = HomeSpotlight(
            title = item.title,
            imageUrl = item.posterUrl,
            facts = listOfNotNull(
                item.parentUnitNumber?.plain()?.let { HomeFact.Season(it) },
                item.unitNumber?.plain()?.let { HomeFact.Episode(it) },
                remaining?.takeIf { it > 0 }?.let { HomeFact.MinutesLeft(it) },
            ),
            overview = null,
        ),
        target = HomeTarget.Resume(item.workId, item.mediaAssetId, item.title),
        progress = item.durationMs?.takeIf { it > 0 }?.let { (item.positionMs.toFloat() / it).coerceIn(0f, 1f) },
    )
}

internal fun feedOf(feed: TvV1HomeVideoFeed): HomeFeed {
    val format = HomeFormat.of(feed.mediaTypeId, feed.mediaSubtypeId)
    val cards = if (feed.isCatalog) feed.catalogItems.map { item ->
        HomeCard(
            key = tvV1HomeCatalogFocusKey(feed, item),
            title = item.title,
            imageUrl = item.posterUrl,
            format = format,
            spotlight = HomeSpotlight(
                title = item.title,
                imageUrl = item.posterUrl,
                facts = listOfNotNull(item.releaseYear?.let { HomeFact.Text(it.toString()) }, item.author?.let { HomeFact.Text(it) }),
                overview = null,
            ),
            target = HomeTarget.Work(item.workId, item.seasonNumber),
        )
    } else feed.items.map { item ->
        HomeCard(
            key = "discover:${feed.key}:${item.mediaTypeId}:${item.workId}",
            title = item.title,
            imageUrl = item.posterUrl ?: item.backdropUrl,
            format = format,
            spotlight = HomeSpotlight(
                title = item.title,
                imageUrl = item.backdropUrl ?: item.posterUrl,
                facts = listOfNotNull(
                    item.releaseYear?.let { HomeFact.Text(it.toString()) },
                    HomeFact.InLibrary.takeIf { item.mediaStateTypeId == MEDIA_STATE_AVAILABLE },
                ),
                overview = item.overview,
            ),
            target = HomeTarget.Work(item.workId),
        )
    }
    return HomeFeed(feed.key, feed.scopeSlug, feed.feedTypeId, format, cards)
}

private fun BigDecimal.plain(): String = stripTrailingZeros().toPlainString()
