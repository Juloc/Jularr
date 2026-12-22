package de.juloc.jularr.tv

import de.juloc.jularr.core.api.catalog.TvCatalogV1Client
import de.juloc.jularr.core.api.catalog.TvCatalogV1Filters
import de.juloc.jularr.core.api.catalog.TvCollectionV1
import de.juloc.jularr.core.api.catalog.TvPageV1
import de.juloc.jularr.core.api.catalog.TvWorkAvailabilityV1
import de.juloc.jularr.core.api.catalog.TvWorkCardV1
import de.juloc.jularr.core.api.catalog.TvWorkEpisodeV1
import de.juloc.jularr.core.model.ClientLibrary
import de.juloc.jularr.core.model.InstanceCapabilities
import de.juloc.jularr.core.model.WatchlistItem

/**
 * API-v1 data flow for the existing Android TV UI.
 *
 * Replaces the active read operations of the old cookie-based TvClientFlow.
 * The legacy models produced here are *presentation-only*: a WorkId remains
 * a WorkId, a WorkUnitId remains a WorkUnitId, and only a genuine MediaAssetId
 * can open a playback session. No /api/client/v1 calls or invented fields.
 */
internal class TvV1ClientFlow(
    private val api: TvCatalogV1Client,
    private val capabilities: InstanceCapabilities,
) {
    data class PageSlice<T>(val items: List<T>, val hasMore: Boolean)

    suspend fun search(query: String): ClientLibrary {
        ensureLibrary()
        return TvV1LegacyUiModels.videoLibrary(videoPage(1, query).items)
    }

    suspend fun watchlist(): List<WatchlistItem> {
        ensureLibrary()
        return TvV1LegacyUiModels.watchlist(watchlistPage(1).items)
    }

    /** Request additional genuine server pages only when the viewer asks for them. */
    suspend fun videoPage(page: Int, query: String? = null, type: TvContentFilter = TvContentFilter.ALL): PageSlice<TvWorkCardV1> {
        ensureLibrary()
        require(page >= 1)
        val result = api.libraryFiltered(
            page = page, pageSize = PageSize,
            // The server's type filter leaves anime out, so anime are named by their subtype.
            filters = when (type) {
                TvContentFilter.ALL -> TvCatalogV1Filters(mediaTypeIds = listOf(1, 2), mediaSubtypeIds = listOf(1))
                TvContentFilter.MOVIES -> TvCatalogV1Filters(mediaTypeIds = listOf(1))
                TvContentFilter.SERIES -> TvCatalogV1Filters(mediaTypeIds = listOf(2))
                TvContentFilter.ANIME -> TvCatalogV1Filters(mediaSubtypeIds = listOf(1))
            },
            query = query?.trim()?.ifEmpty { null },
        )
        check(result.page == page && result.pageSize == PageSize)
        return PageSlice(result.items, result.items.size == PageSize)
    }

    /** Collections are optional. Never use the Watchlist permission as a substitute. */
    fun canReadCollections(): Boolean =
        capabilities.hasModule("Library") &&
            capabilities.hasModule("Collections") &&
            capabilities.hasPermission("profile.collections")

    suspend fun collections(): List<TvCollectionV1> {
        check(canReadCollections()) { "This profile cannot access collections." }
        return api.collections().filter { it.id > 0 && it.name.isNotBlank() }
    }

    suspend fun collectionPage(collectionId: Long, page: Int): PageSlice<TvWorkCardV1> {
        check(canReadCollections()) { "This profile cannot access collections." }
        require(collectionId > 0 && page >= 1)
        val result = api.collectionWorks(collectionId, page, PageSize)
        check(result.page == page && result.pageSize == PageSize)
        return PageSlice(
            result.items.filter { TvV1LegacyUiModels.isVideo(it.mediaTypeId) },
            result.items.size == PageSize,
        )
    }

    /** Server-sorted video-only favorites; never pretend partial pages are globally sorted. */
    suspend fun watchlistPage(page: Int, sortTypeId: Int = 1): PageSlice<TvWorkCardV1> {
        ensureLibrary()
        require(page >= 1 && sortTypeId in listOf(1, 2))
        val result = api.watchlistFiltered(
            page = page, pageSize = PageSize,
            filters = TvCatalogV1Filters(
                mediaTypeIds = listOf(1, 2),
                mediaSubtypeIds = listOf(1),
            ),
            sortTypeId = sortTypeId,
        )
        check(result.page == page && result.pageSize == PageSize)
        return PageSlice(result.items, result.items.size == PageSize)
    }

    private fun ensureLibrary() {
        check(capabilities.hasModule("Library") && capabilities.hasPermission("profile.media.read")) {
            "Die Bibliothek ist für diesen TV-Account nicht freigegeben."
        }
    }

    private companion object {
        const val PageSize = 100
    }
}
