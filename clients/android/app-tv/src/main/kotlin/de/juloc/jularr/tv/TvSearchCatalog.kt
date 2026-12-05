package de.juloc.jularr.tv

import de.juloc.jularr.core.api.catalog.TvCatalogV1Client

/** A title found in the whole catalog (Discover), not only the library. It always opens as a Work. */
internal data class TvSearchHit(
    val workId: Long,
    val seasonNumber: Int?,
    val title: String,
    val releaseYear: Int?,
    val posterUrl: String?,
    val backdropUrl: String?,
    val overview: String?,
    val inLibrary: Boolean,
)

/**
 * The catalog half of Search: matches for a query, or what is popular right now while the query is empty,
 * so Search always suggests something to watch. Anime come from the anime catalog, films and series from TMDB.
 */
internal class TvSearchCatalog(private val catalog: TvCatalogV1Client) {
    suspend fun load(query: String, filter: TvContentFilter): List<TvSearchHit> {
        val text = query.trim()
        val hits = when (filter) {
            TvContentFilter.ANIME -> {
                val items = if (text.isEmpty()) catalog.discoverCatalogFeed(SERIES, TRENDING, ANIME)
                else catalog.discoverCatalogSearch(SERIES, text, ANIME)
                items.map {
                    TvSearchHit(it.workId, it.seasonNumber, it.title, it.releaseYear, it.posterUrl, null, null,
                        it.mediaStateTypeId == MEDIA_STATE_AVAILABLE)
                }
            }
            else -> {
                val type = when (filter) {
                    TvContentFilter.MOVIES -> MOVIE
                    TvContentFilter.SERIES -> SERIES
                    else -> null
                }
                val items = if (text.isEmpty()) catalog.discoverShelves().flatMap { it.items }
                else catalog.discoverSearch(text, type)
                items.filter { it.mediaTypeId == MOVIE || it.mediaTypeId == SERIES }
                    .filter { type == null || it.mediaTypeId == type }
                    .map {
                        TvSearchHit(it.workId, null, it.title, it.releaseYear, it.posterUrl ?: it.backdropUrl,
                            it.backdropUrl, it.overview, it.mediaStateTypeId == MEDIA_STATE_AVAILABLE)
                    }
            }
        }
        return hits.filter { it.workId > 0 && it.title.isNotBlank() }.distinctBy { it.workId to it.seasonNumber }
    }

    private companion object {
        const val MOVIE = 1
        const val SERIES = 2
        const val ANIME = 1
        const val TRENDING = 1
    }
}
