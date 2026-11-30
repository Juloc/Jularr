package de.juloc.jularr.tv

import de.juloc.jularr.core.api.catalog.TvDiscoverCatalogItemV1

/**
 * Catalog-backed video scopes (for example Anime) use provider namespaces and
 * external IDs. These are distinct from TMDB IDs and Jularr WorkIds.
 */
internal fun tvV1HomeCatalogFocusKey(
    feed: TvV1HomeVideoFeed,
    item: TvDiscoverCatalogItemV1,
) = "catalog:${feed.key}:${item.namespace}:${item.externalId}"
