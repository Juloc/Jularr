package de.juloc.jularr.tv

import de.juloc.jularr.core.api.DeviceTokenStore
import de.juloc.jularr.core.api.catalog.HttpTvCatalogV1Client
import de.juloc.jularr.core.api.catalog.TvCatalogV1Client
import de.juloc.jularr.core.api.catalog.TvCatalogV1Filters
import de.juloc.jularr.core.api.catalog.TvPageV1
import de.juloc.jularr.core.api.catalog.TvWorkAvailabilityV1
import de.juloc.jularr.core.api.catalog.TvWorkCardV1
import de.juloc.jularr.core.api.catalog.TvWorkDetailsV1
import de.juloc.jularr.core.api.catalog.TvWorkEpisodeV1
import de.juloc.jularr.core.api.catalog.TvWorkSeasonV1
import de.juloc.jularr.core.model.InstanceCapabilities
import kotlinx.coroutines.runBlocking
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertThrows
import org.junit.Assert.assertTrue
import org.junit.Test

class TvV1ClientFlowMigrationTest {
    private val permissions = InstanceCapabilities(
        permissions = listOf("profile.media.read", "profile.playback"),
        modules = listOf("Library", "Playback", "HomeLayout"),
    )
    private val fallback = HttpTvCatalogV1Client(
        "http://127.0.0.1:1", DeviceTokenStore("test-token"),
    )

    private fun card(id: Long, mediaType: Int = 2) = TvWorkCardV1(
        id = id, mediaTypeId = mediaType, mediaSubtypeId = if (mediaType == 2) 1 else null,
        title = "Test $id", releaseYear = 2026, posterUrl = null,
        rating = null, mediaStateTypeId = 1, isWatchlisted = true,
        availabilityStateId = 2, availableUnits = 0, monitoredUnits = 2,
        audioLanguages = emptyList(), subtitleLanguages = emptyList(),
        progressStateId = 1, progressPercent = 0,
    )

    private fun work(id: Long) = TvWorkDetailsV1(
        id = id, mediaTypeId = 2, mediaSubtypeId = 1,
        canonicalTitle = "Test series", isWatchlisted = true,
        releaseYear = 2026, overview = null, posterUrl = null,
        backdropUrl = null, plexUrl = null, platforms = emptyList(),
        franchiseId = null, franchiseName = null, isRequestable = false,
        requestStatusTypeId = null, runtimeMinutes = null, genres = null,
        trailerKey = null, studio = null, availabilityStateId = 2,
        availableUnits = 1, monitoredUnits = 2, progressStateId = 1,
        progressPercent = 0, rating = null, ratingSource = null,
        originalTitle = null, releasedOn = null, originalLanguage = null,
        franchisePosition = null,
    )

    @Test fun searchUsesActualServerSideVideoFilters() = runBlocking {
        val seenQueries = mutableListOf<String?>()
        val seenTypes = mutableListOf<List<Int>>()
        val seenSubtypes = mutableListOf<List<Int>>()
        val backend = object : TvCatalogV1Client by fallback {
            override suspend fun libraryFiltered(
                page: Int, pageSize: Int, filters: TvCatalogV1Filters,
                query: String?, sortTypeId: Int?,
            ): TvPageV1<TvWorkCardV1> {
                seenQueries.add(query)
                seenTypes.add(filters.mediaTypeIds.orEmpty())
                seenSubtypes.add(filters.mediaSubtypeIds)
                return TvPageV1(listOf(card(701)), page, pageSize)
            }
        }
        val flow = TvV1ClientFlow(backend, permissions)
        assertEquals(listOf("701"), flow.search("Anime").anime.map { it.id })
        assertEquals(listOf("Anime"), seenQueries)
        assertEquals(listOf(listOf(1, 2)), seenTypes)
        assertEquals(listOf(listOf(1)), seenSubtypes)
    }

    @Test fun favoritesUseActualVideoAndAnimeFiltersAndServerSort() = runBlocking {
        val requests = mutableListOf<Triple<Int, TvCatalogV1Filters, Int?>>()
        val backend = object : TvCatalogV1Client by fallback {
            override suspend fun watchlistFiltered(
                page: Int, pageSize: Int, filters: TvCatalogV1Filters, sortTypeId: Int?,
            ): TvPageV1<TvWorkCardV1> {
                requests.add(Triple(page, filters, sortTypeId))
                return TvPageV1(listOf(card(701)), page, pageSize)
            }
        }
        val flow = TvV1ClientFlow(backend, permissions)
        assertEquals(701L, flow.watchlistPage(1, 1).items.single().id)
        assertEquals(701L, flow.watchlistPage(2, 2).items.single().id)
        assertEquals(listOf(1, 2), requests.map { it.first })
        assertEquals(listOf(1, 2), requests.map { it.third })
        assertTrue(requests.all { it.second.mediaTypeIds == listOf(1, 2) })
        assertTrue(requests.all { it.second.mediaSubtypeIds == listOf(1) })
    }

    @Test fun libraryAfterTwoThousandWorksKeepsRealServerPages() = runBlocking {
        val requestedPages = mutableListOf<Int>()
        val backend = object : TvCatalogV1Client by fallback {
            override suspend fun libraryFiltered(
                page: Int, pageSize: Int, filters: TvCatalogV1Filters,
                query: String?, sortTypeId: Int?,
            ): TvPageV1<TvWorkCardV1> {
                requestedPages.add(page)
                val items = if (page == 22) listOf(card(2_101), card(2_102))
                    else (1..100).map { card((page - 1) * 100L + it) }
                return TvPageV1(items, page, pageSize)
            }
        }
        val flow = TvV1ClientFlow(backend, permissions)
        val first = flow.videoPage(1)
        val beyond = flow.videoPage(21)
        val last = flow.videoPage(22)
        assertTrue(first.hasMore)
        assertTrue(beyond.hasMore)
        assertFalse(last.hasMore)
        assertEquals(listOf(1, 21, 22), requestedPages)
        assertEquals(2_102L, last.items.last().id)
    }

    @Test fun incompatibleOrUnauthorizedMediaMustNotBeShownAsLoaded() {
        val noPermission = InstanceCapabilities(
            permissions = emptyList(), modules = listOf("Library"),
        )
        val flow = TvV1ClientFlow(fallback, noPermission)
        assertThrows(IllegalStateException::class.java) {
            runBlocking { flow.search("Anime") }
        }
    }
}
