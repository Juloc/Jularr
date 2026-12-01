package de.juloc.jularr.tv

import de.juloc.jularr.core.api.DeviceTokenStore
import de.juloc.jularr.core.api.catalog.HttpTvCatalogV1Client
import de.juloc.jularr.core.api.catalog.TvCatalogV1Client
import de.juloc.jularr.core.api.catalog.TvDiscoverCatalogItemV1
import de.juloc.jularr.core.api.catalog.TvDiscoverItemV1
import de.juloc.jularr.core.api.catalog.TvDiscoverShelfV1
import kotlinx.coroutines.runBlocking
import org.junit.Assert.assertEquals
import org.junit.Test

class TvSearchCatalogTest {
    private val fallback = HttpTvCatalogV1Client("http://127.0.0.1:1", DeviceTokenStore("test-token"))

    private fun item(workId: Long, type: Int, state: Int = 1) = TvDiscoverItemV1(
        mediaTypeId = type, tmdbId = workId.toInt(), workId = workId, title = "Title $workId",
        releaseYear = 2025, overview = "Story", posterUrl = "/p/$workId.jpg", backdropUrl = "/b/$workId.jpg",
        mediaStateTypeId = state, plexUrl = null, rating = null, trailerKey = null,
    )

    @Test fun emptyQuerySuggestsPopularFilmsAndSeriesOnce() = runBlocking {
        val client = object : TvCatalogV1Client by fallback {
            override suspend fun discoverShelves(scopeSlug: String?) = listOf(
                TvDiscoverShelfV1("movies", 1, listOf(item(1, 1), item(2, 1, MEDIA_STATE_AVAILABLE)), emptyList()),
                TvDiscoverShelfV1("series", 1, listOf(item(3, 2), item(1, 1), item(4, 3)), emptyList()),
            )
        }
        val hits = TvSearchCatalog(client).load("  ", TvContentFilter.ALL)
        assertEquals(listOf(1L, 2L, 3L), hits.map { it.workId })
        assertEquals(listOf(false, true, false), hits.map { it.inLibrary })
    }

    @Test fun queryAsksTheCatalogForTheChosenTypeOnly() = runBlocking {
        var asked: Pair<String, Int?>? = null
        val client = object : TvCatalogV1Client by fallback {
            override suspend fun discoverSearch(query: String, mediaTypeId: Int?, page: Int): List<TvDiscoverItemV1> {
                asked = query to mediaTypeId
                return listOf(item(5, 1), item(6, 2))
            }
        }
        val hits = TvSearchCatalog(client).load(" dune ", TvContentFilter.MOVIES)
        assertEquals("dune" to 1, asked)
        assertEquals(listOf(5L), hits.map { it.workId })
    }

    @Test fun animeComeFromTheAnimeCatalogWithTheirSeason() = runBlocking {
        val client = object : TvCatalogV1Client by fallback {
            override suspend fun discoverCatalogSearch(mediaTypeId: Int, query: String, mediaSubtypeId: Int?) = listOf(
                TvDiscoverCatalogItemV1("anilist", "1", "Frieren", 2023, null, 77, "/f.jpg", 9.0, null, seasonNumber = 2),
                TvDiscoverCatalogItemV1("anilist", "2", "", 2023, null, 78, null, null, null),
            )
        }
        val hits = TvSearchCatalog(client).load("frieren", TvContentFilter.ANIME)
        assertEquals(listOf(77L to 2), hits.map { it.workId to it.seasonNumber })
    }
}
