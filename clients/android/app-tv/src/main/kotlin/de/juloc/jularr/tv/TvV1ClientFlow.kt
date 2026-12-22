package de.juloc.jularr.tv

import de.juloc.jularr.core.api.catalog.TvCatalogV1Client
import de.juloc.jularr.core.api.catalog.TvCatalogV1Filters
import de.juloc.jularr.core.api.catalog.TvWorkCardV1
import de.juloc.jularr.core.model.InstanceCapabilities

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

    private fun ensureLibrary() {
        check(capabilities.hasModule("Library") && capabilities.hasPermission("profile.media.read")) {
            "Die Bibliothek ist für diesen TV-Account nicht freigegeben."
        }
    }

    private companion object {
        const val PageSize = 100
    }
}
