package de.juloc.jularr.core.app.home

import de.juloc.jularr.core.api.catalog.TvContinueItemV1
import de.juloc.jularr.core.api.catalog.TvDiscoverCatalogItemV1
import de.juloc.jularr.core.api.catalog.TvDiscoverItemV1
import de.juloc.jularr.core.api.catalog.TvDiscoverTasteShelfV1
import de.juloc.jularr.core.api.catalog.TvWorkCardV1
import de.juloc.jularr.core.app.media.CoverUnits
import de.juloc.jularr.core.app.media.MediaTypes
import de.juloc.jularr.core.app.media.TitleFormat
import de.juloc.jularr.core.app.request.RequestKind
import de.juloc.jularr.core.app.request.RequestedTitle
import de.juloc.jularr.core.app.request.requestMark
import java.math.BigDecimal

/** MediaStateType.Available on the server. */
private const val MEDIA_STATE_AVAILABLE = 3
private const val MS_PER_MINUTE = 60_000L

fun libraryCard(card: TvWorkCardV1): HomeCard? {
    if (!MediaTypes.isVideo(card.mediaTypeId)) return null
    return HomeCard(
        key = "work:${card.id}", title = card.title, imageUrl = card.posterUrl, backdropUrl = null, overview = null,
        year = card.releaseYear, rating = card.rating, format = TitleFormat.of(card.mediaTypeId, card.mediaSubtypeId),
        inLibrary = true, target = HomeTarget.Work(card.id),
        audioLanguages = card.audioLanguages, subtitleLanguages = card.subtitleLanguages,
        units = CoverUnits(card.availabilityStateId, card.availableUnits, card.monitoredUnits),
        watchlisted = card.isWatchlisted,
    )
}

fun continueCard(item: TvContinueItemV1): HomeCard {
    val remaining = item.durationMs?.takeIf { it > item.positionMs }?.let { (it - item.positionMs) / MS_PER_MINUTE }
    return HomeCard(
        key = "continue:${item.mediaAssetId}", title = item.title, imageUrl = item.posterUrl, backdropUrl = null,
        overview = null, year = item.releaseYear, rating = null,
        format = TitleFormat.of(item.mediaTypeId, item.mediaSubtypeId), inLibrary = true,
        target = HomeTarget.Resume(item.workId, item.mediaAssetId),
        progress = item.durationMs?.takeIf { it > 0 }?.let { (item.positionMs.toFloat() / it).coerceIn(0f, 1f) },
        resume = HomeResume(item.parentUnitNumber?.plain(), item.unitNumber?.plain(), remaining?.takeIf { it > 0 }),
    )
}

fun discoverCard(key: String, item: TvDiscoverItemV1, format: TitleFormat) = HomeCard(
    key = key, title = item.title, imageUrl = item.posterUrl ?: item.backdropUrl, backdropUrl = item.backdropUrl,
    overview = item.overview, year = item.releaseYear, rating = item.rating, format = format,
    inLibrary = item.mediaStateTypeId == MEDIA_STATE_AVAILABLE, target = HomeTarget.Work(item.workId),
)

fun catalogCard(key: String, item: TvDiscoverCatalogItemV1, format: TitleFormat) = HomeCard(
    key = key, title = item.title, imageUrl = item.posterUrl, backdropUrl = null, overview = null,
    year = item.releaseYear, rating = item.rating, format = format,
    inLibrary = item.mediaStateTypeId == MEDIA_STATE_AVAILABLE, target = HomeTarget.Work(item.workId),
)

/** The profile's "for you" part of one type; anime come as catalog entries, and films and series are one kind there. */
fun tasteOf(shelf: TvDiscoverTasteShelfV1): HomeTasteShelf {
    val prefix = "taste:${shelf.scopeSlug}"
    val items = shelf.items.map { discoverCard("$prefix:${it.mediaTypeId}:${it.workId}", it, TitleFormat.of(it.mediaTypeId, null)) }
    val catalog = shelf.catalogItems.map { catalogCard("$prefix:${it.namespace}:${it.externalId}", it, TitleFormat.ANIME) }
    return HomeTasteShelf(shelf.scopeSlug, items + catalog)
}

fun requestCard(title: RequestedTitle) = HomeCard(
    key = "request:${title.workId}", title = title.title, imageUrl = title.imageUrl, backdropUrl = null, overview = null,
    year = null, rating = null, format = title.format, inLibrary = title.request.kind == RequestKind.Done,
    target = HomeTarget.Work(title.workId), mark = requestMark(title.request), request = title.request,
)

private fun BigDecimal.plain(): String = stripTrailingZeros().toPlainString()
