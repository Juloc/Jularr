package de.juloc.jularr.tv

import de.juloc.jularr.core.api.AppApiException
import de.juloc.jularr.core.api.DeviceTokenStore
import de.juloc.jularr.core.api.catalog.HttpTvCatalogV1Client
import de.juloc.jularr.core.api.catalog.TvCatalogV1Client
import de.juloc.jularr.core.api.catalog.TvDiscoverCatalogItemV1
import de.juloc.jularr.core.api.catalog.TvDiscoverItemV1
import de.juloc.jularr.core.api.catalog.TvDiscoverScopeV1
import de.juloc.jularr.core.api.catalog.TvDiscoverShelfV1
import kotlinx.coroutines.delay
import kotlinx.coroutines.runBlocking
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertThrows
import org.junit.Assert.assertTrue
import org.junit.Test
import java.util.concurrent.atomic.AtomicInteger

class TvV1HomeDiscoverFlowTest {
    private val fallback = HttpTvCatalogV1Client(
        "http://127.0.0.1:1", DeviceTokenStore("test-token"),
    )
    private val scopes = listOf(
        TvDiscoverScopeV1("movies", 1, null, false, listOf(1, 2, 3, 4)),
        TvDiscoverScopeV1("anime", 2, 1, false, listOf(1, 2)),
    )
    private fun item(id: Int) = TvDiscoverItemV1(
        mediaTypeId = 1, tmdbId = id, workId = id.toLong(), title = "Movie $id",
        releaseYear = 2026, overview = null, posterUrl = null, backdropUrl = null,
        mediaStateTypeId = 1, plexUrl = null, rating = null, trailerKey = null,
    )

    @Test fun cachedShelvesAppearBeforeParallelProviderFallbackAndKeepScopedIdentity() = runBlocking {
        val active = AtomicInteger()
        val maximum = AtomicInteger()
        val called = mutableListOf<Int>()
        val cached = listOf(TvDiscoverShelfV1(
            "movies", 1, listOf(item(1001)), emptyList(),
        ))
        val client = object : TvCatalogV1Client by fallback {
            override suspend fun discoverScopes() = scopes
            override suspend fun discoverShelves(scopeSlug: String?) = cached
            override suspend fun discoverFeed(mediaTypeId: Int, feedTypeId: Int, page: Int):
                List<TvDiscoverItemV1> {
                synchronized(called) { called.add(feedTypeId) }
                val count = active.incrementAndGet()
                maximum.updateAndGet { maxOf(it, count) }
                try {
                    delay(30)
                    return listOf(item(2000 + feedTypeId))
                } finally {
                    active.decrementAndGet()
                }
            }
        }
        val updates = mutableListOf<List<TvV1HomeVideoFeed>>()
        val result = TvV1HomeDiscoverFlow(
            client, providerTimeoutMs = 2_000L, providerConcurrency = 3,
        ).load { updates.add(it) }.feeds
        assertEquals(listOf(1), updates.first().map { it.feedTypeId })
        assertEquals(listOf(1, 2, 3, 4), result.map { it.feedTypeId })
        assertEquals(listOf(2, 3, 4), called.sorted())
        assertTrue("Missing provider feeds must be loaded in parallel", maximum.get() > 1)
        assertEquals(1001, result.first().items.single().tmdbId)
        assertEquals(1001L, result.first().items.single().workId)
        assertEquals(1, result.first().mediaTypeId)
        // No generic movie result can claim to be part of the Anime scope.
        assertFalse(result.any { it.scopeSlug == "anime" })
    }

    @Test fun animeCatalogShelvesUseNamespacedIdsAndSubtypeWithoutTmdbFallback() = runBlocking {
        val catalogScope = TvDiscoverScopeV1("anime", 2, 1, true, listOf(1, 2))
        val catalogItem = TvDiscoverCatalogItemV1(
            namespace = "anilist", externalId = "456789", title = "Anime title",
            releaseYear = 2026, author = null, workId = 900,
            posterUrl = null, rating = null, mediaStateTypeId = null,
        )
        val requested = mutableListOf<Triple<Int, Int, Int?>>()
        val client = object : TvCatalogV1Client by fallback {
            override suspend fun discoverScopes() = listOf(catalogScope)
            override suspend fun discoverShelves(scopeSlug: String?) =
                listOf(TvDiscoverShelfV1("anime", 1, emptyList(), listOf(catalogItem)))
            override suspend fun discoverCatalogFeed(
                mediaTypeId: Int, feedTypeId: Int, mediaSubtypeId: Int?,
            ): List<TvDiscoverCatalogItemV1> {
                requested.add(Triple(mediaTypeId, feedTypeId, mediaSubtypeId))
                return listOf(catalogItem.copy(externalId = "other"))
            }
            override suspend fun discoverFeed(
                mediaTypeId: Int, feedTypeId: Int, page: Int,
            ): List<TvDiscoverItemV1> {
                error("An Anime catalog scope must never be mapped to TMDB")
            }
        }
        val changes = mutableListOf<List<TvV1HomeVideoFeed>>()
        val result = TvV1HomeDiscoverFlow(client).load { changes.add(it) }.feeds
        assertEquals(1, changes.first().size)
        assertEquals(listOf(Triple(2, 2, 1)), requested)
        assertEquals(listOf(1, 2), result.map { it.feedTypeId })
        assertTrue(result.all { it.isCatalog && it.items.isEmpty() })
        assertEquals("anilist", result.first().catalogItems.single().namespace)
        assertEquals("456789", result.first().catalogItems.single().externalId)
        assertEquals("catalog:anime:1:anilist:456789",
            tvV1HomeCatalogFocusKey(result.first(), result.first().catalogItems.single()))
    }

    @Test fun oneUnavailableProviderDoesNotHideOtherCachedOrRankedShelves() = runBlocking {
        val client = object : TvCatalogV1Client by fallback {
            override suspend fun discoverScopes() = scopes.take(1)
            override suspend fun discoverShelves(scopeSlug: String?) = listOf(
                TvDiscoverShelfV1("movies", 1, listOf(item(47)), emptyList()),
            )
            override suspend fun discoverFeed(mediaTypeId: Int, feedTypeId: Int, page: Int):
                List<TvDiscoverItemV1> {
                if (feedTypeId == 2) throw IllegalStateException("offline provider")
                return listOf(item(feedTypeId))
            }
        }
        val result = TvV1HomeDiscoverFlow(client).load {}
        assertEquals(listOf(1, 3, 4), result.feeds.map { it.feedTypeId })
        assertEquals(47, result.feeds.first().items.single().tmdbId)
        assertEquals(setOf("movies:2"), result.failed)
    }

    @Test fun anEmptyProviderAnswerIsNoFailure() = runBlocking {
        val client = object : TvCatalogV1Client by fallback {
            override suspend fun discoverScopes() = scopes.take(1)
            override suspend fun discoverShelves(scopeSlug: String?) = emptyList<TvDiscoverShelfV1>()
            override suspend fun discoverFeed(mediaTypeId: Int, feedTypeId: Int, page: Int) = emptyList<TvDiscoverItemV1>()
        }
        assertTrue(TvV1HomeDiscoverFlow(client).load {}.failed.isEmpty())
    }

    @Test fun trendingIsLoadedEvenWhenTheServerListsOtherFeedsOnly() = runBlocking {
        val asked = mutableListOf<Int>()
        val client = object : TvCatalogV1Client by fallback {
            override suspend fun discoverScopes() = scopes.take(1)
            override suspend fun discoverShelves(scopeSlug: String?) = emptyList<TvDiscoverShelfV1>()
            override suspend fun discoverFeed(mediaTypeId: Int, feedTypeId: Int, page: Int): List<TvDiscoverItemV1> {
                synchronized(asked) { asked.add(feedTypeId) }
                return listOf(item(feedTypeId))
            }
        }
        val result = TvV1HomeDiscoverFlow(client).load(wanted = listOf("movies" to 3)) {}
        assertEquals(listOf(1, 3), asked.sorted())
        assertEquals(listOf(1, 3), result.feeds.map { it.feedTypeId })
    }

    @Test fun badCachedCatalogPairDoesNotSuppressValidProviderFallback() = runBlocking {
        val anime = TvDiscoverScopeV1("anime", 2, 1, true, listOf(1))
        val item = TvDiscoverCatalogItemV1(
            namespace = "anilist", externalId = "17", title = "Correct anime",
            releaseYear = 2026, author = null, workId = 900,
            posterUrl = null, rating = null, mediaStateTypeId = null,
        )
        val client = object : TvCatalogV1Client by fallback {
            override suspend fun discoverScopes() = listOf(anime)
            override suspend fun discoverShelves(scopeSlug: String?) = listOf(
                TvDiscoverShelfV1("anime", 1, emptyList(), emptyList()),
            )
            override suspend fun discoverCatalogFeed(
                mediaTypeId: Int, feedTypeId: Int, mediaSubtypeId: Int?,
            ) = listOf(item)
        }
        val result = TvV1HomeDiscoverFlow(client).load {}.feeds
        assertEquals("17", result.single().catalogItems.single().externalId)
        assertEquals("anime", result.single().scopeSlug)
    }

    @Test fun unauthorizedProviderResponseMustPropagateInsteadOfHidingProfileExpiry() {
        val client = object : TvCatalogV1Client by fallback {
            override suspend fun discoverScopes() = scopes.take(1)
            override suspend fun discoverShelves(scopeSlug: String?) = emptyList<TvDiscoverShelfV1>()
            override suspend fun discoverFeed(mediaTypeId: Int, feedTypeId: Int, page: Int):
                List<TvDiscoverItemV1> =
                throw AppApiException(401, "unauthorized", "error.unauthorized", null, "expired")
        }
        assertThrows(AppApiException::class.java) {
            runBlocking { TvV1HomeDiscoverFlow(client).load {} }
        }
    }
}
