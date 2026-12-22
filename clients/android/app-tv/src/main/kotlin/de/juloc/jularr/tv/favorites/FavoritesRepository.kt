package de.juloc.jularr.tv.favorites

import de.juloc.jularr.core.api.catalog.TvCatalogV1Client
import de.juloc.jularr.core.api.catalog.TvCatalogV1Filters
import de.juloc.jularr.core.model.InstanceCapabilities
import de.juloc.jularr.tv.TvLanguages
import de.juloc.jularr.tv.grid.GridItem
import de.juloc.jularr.tv.grid.GridPage
import de.juloc.jularr.tv.grid.gridRequest
import de.juloc.jularr.tv.home.libraryCard
import de.juloc.jularr.tv.library.TitleListRepository
import de.juloc.jularr.tv.tvCardMark

/** GET /api/v1/watchlist: everything remembered, newest first, in the library or not. */
internal class FavoritesRepository(
    api: TvCatalogV1Client,
    capabilities: InstanceCapabilities,
    languages: (suspend () -> TvLanguages?)? = null,
) : TitleListRepository<Unit>(api, capabilities, languages) {
    override suspend fun page(filter: Unit, page: Int): GridPage = gridRequest {
        ensureReadable()
        val result = api.watchlistFiltered(
            page = page, pageSize = PAGE_SIZE,
            // Films, series and anime; books have no page on the TV.
            filters = TvCatalogV1Filters(mediaTypeIds = listOf(1, 2), mediaSubtypeIds = listOf(1)),
        )
        val languages = wanted()
        val items = result.items.mapNotNull { work ->
            libraryCard(work)?.let { card ->
                val here = FavoritesLogic.isHere(work)
                GridItem(card.copy(inLibrary = here, mark = tvCardMark(here, card.audioLanguages, card.subtitleLanguages, languages)), true)
            }
        }
        GridPage(items, result.items.size == PAGE_SIZE)
    }

    private companion object {
        const val PAGE_SIZE = 70
    }
}
