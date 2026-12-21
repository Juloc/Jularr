package de.juloc.jularr.tv

import de.juloc.jularr.core.api.catalog.TvDiscoverCatalogItemV1
import de.juloc.jularr.core.api.catalog.TvDiscoverItemV1
import de.juloc.jularr.core.api.catalog.TvDiscoverScopeV1
import de.juloc.jularr.core.api.catalog.TvDiscoverShelfV1

/** Canonical provider scope/ID data; a TMDB ID is NEVER a WorkId. */
data class TvV1HomeVideoFeed(
    val scopeSlug: String,
    val mediaTypeId: Int,
    val mediaSubtypeId: Int?,
    val feedTypeId: Int,
    val items: List<TvDiscoverItemV1>,
    val catalogItems: List<TvDiscoverCatalogItemV1> = emptyList(),
    val isCatalog: Boolean = false,
) {
    val key: String get() = "$scopeSlug:$feedTypeId"
}

internal fun tvV1HomeVideoFeeds(
    scopes: List<TvDiscoverScopeV1>,
    shelves: List<TvDiscoverShelfV1>,
    allowed: (TvDiscoverScopeV1, Int) -> Boolean = { _, feed -> feed in 1..4 },
): List<TvV1HomeVideoFeed> =
    scopes.filter { it.mediaTypeId == 1 || it.mediaTypeId == 2 }
        .flatMap { scope ->
            scope.feeds.filter { allowed(scope, it) }.distinct().sorted().mapNotNull { feed ->
                val kept = shelves.firstOrNull {
                    it.scopeSlug == scope.slug && it.discoverFeedTypeId == feed
                }
                val items = if (scope.isCatalog) emptyList() else kept?.items.orEmpty()
                    .filter { it.mediaTypeId == scope.mediaTypeId }
                    .distinctBy { it.workId }
                val catalog = if (scope.isCatalog) kept?.catalogItems.orEmpty()
                    .sortedByDescending { it.mediaStateTypeId == MEDIA_STATE_AVAILABLE }
                    .distinctBy { it.namespace to it.externalId }
                    else emptyList()
                if (items.isEmpty() && catalog.isEmpty()) null else TvV1HomeVideoFeed(
                    scope.slug, scope.mediaTypeId, scope.mediaSubtypeId, feed, items,
                    catalogItems = catalog,
                    isCatalog = scope.isCatalog,
                )
            }
        }
