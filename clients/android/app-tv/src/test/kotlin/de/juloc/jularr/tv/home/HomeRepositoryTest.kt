package de.juloc.jularr.tv.home

import de.juloc.jularr.core.api.AppApiException
import de.juloc.jularr.core.api.DeviceTokenStore
import de.juloc.jularr.core.api.catalog.HttpTvCatalogV1Client
import de.juloc.jularr.core.api.catalog.TvCatalogV1Client
import de.juloc.jularr.core.api.catalog.TvCatalogV1Filters
import de.juloc.jularr.core.api.catalog.TvContinueItemV1
import de.juloc.jularr.core.api.catalog.TvDiscoverScopeV1
import de.juloc.jularr.core.api.catalog.TvDiscoverTasteShelfV1
import de.juloc.jularr.core.api.catalog.TvHomeRowV1
import de.juloc.jularr.core.api.catalog.TvHomeShelfV1
import de.juloc.jularr.core.api.catalog.TvPageV1
import de.juloc.jularr.core.api.catalog.TvWorkCardV1
import de.juloc.jularr.core.model.InstanceCapabilities
import de.juloc.jularr.tv.TvV1ClientFlow
import kotlinx.coroutines.flow.toList
import kotlinx.coroutines.runBlocking
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.IOException

class HomeRepositoryTest {
    private val granted = InstanceCapabilities(
        permissions = listOf("profile.media.read", "profile.playback"),
        modules = listOf("Library", "Playback", "HomeLayout"),
    )
    private val fallback = HttpTvCatalogV1Client("http://127.0.0.1:1", DeviceTokenStore("test-token"))

    private fun repository(client: TvCatalogV1Client, capabilities: InstanceCapabilities = granted) =
        HomeRepository(client, TvV1ClientFlow(client, capabilities), capabilities)

    private fun client(
        rows: List<TvHomeRowV1>? = listOf(
            TvHomeRowV1("continue", "Weiter", null, null),
            TvHomeRowV1("discover", "Trends", "movies", 1),
            TvHomeRowV1("series", "Serien", null, null),
        ),
        continueItems: List<TvContinueItemV1> = listOf(continueItem(9002)),
        shelves: List<TvHomeShelfV1> = emptyList(),
    ) = object : TvCatalogV1Client by fallback {
        override suspend fun libraryFiltered(
            page: Int, pageSize: Int, filters: TvCatalogV1Filters, query: String?, sortTypeId: Int?,
        ): TvPageV1<TvWorkCardV1> = TvPageV1(listOf(workCard(701), workCard(702, mediaType = 3)), page, pageSize)
        override suspend fun continueWatching() = continueItems
        override suspend fun tvHome() = rows
        override suspend fun homeLayout() = shelves
        override suspend fun discoverScopes(): List<TvDiscoverScopeV1> = throw IOException("provider is down")
    }

    @Test
    fun localRowsArriveEvenThoughTheProviderFails() = runBlocking {
        val parts = repository(client()).load().toList()
        val library = parts.filterIsInstance<HomePart.Library>().single()
        assertEquals(listOf("anime:701"), library.cards.map { it.key })
        assertEquals(listOf("v1continue:9002"), parts.filterIsInstance<HomePart.Continue>().single().cards.map { it.key })
        assertTrue(parts.filterIsInstance<HomePart.Layout>().single().layout is HomeLayout.Server)
        val failures = parts.filterIsInstance<HomePart.Failed>()
        assertEquals(setOf(HomePart.Source.Feeds, HomePart.Source.Taste), failures.map { it.source }.toSet())
    }

    @Test
    fun aFailingLibraryDoesNotHideContinueWatchingOrTheLayout() = runBlocking {
        val broken = object : TvCatalogV1Client by client() {
            override suspend fun libraryFiltered(
                page: Int, pageSize: Int, filters: TvCatalogV1Filters, query: String?, sortTypeId: Int?,
            ): TvPageV1<TvWorkCardV1> = throw AppApiException(500, "boom", "key", null, "boom")
        }
        val parts = repository(broken).load().toList()
        assertEquals(HomeError.Unreachable, parts.filterIsInstance<HomePart.Failed>().first { it.source == HomePart.Source.Library }.error)
        assertEquals(1, parts.filterIsInstance<HomePart.Continue>().size)
        assertEquals(1, parts.filterIsInstance<HomePart.Layout>().size)
    }

    @Test
    fun tasteKeepsOnlyTheRowsWithoutAGenre() = runBlocking {
        fun shelf(genre: Int?, scope: String) = TvDiscoverTasteShelfV1(genre, scope, emptyList(), emptyList())
        val withTaste = object : TvCatalogV1Client by client() {
            override suspend fun discoverTaste(scopeSlugs: List<String>) =
                listOf(shelf(null, "movies"), shelf(18, "movies"), shelf(null, "anime"))
        }
        val taste = repository(withTaste).load().toList().filterIsInstance<HomePart.Taste>().single()
        assertEquals(listOf("movies", "anime"), taste.shelves.map { it.scopeSlug })
    }

    @Test
    fun onlyVideoContinueItemsAreKept() = runBlocking {
        val items = listOf(continueItem(1), continueItem(2, mediaType = 3, assetType = 2))
        val part = repository(client(continueItems = items)).refreshContinue() as HomePart.Continue
        assertEquals(listOf("v1continue:1"), part.cards.map { it.key })
    }

    @Test
    fun withoutPlaybackRightsThereIsNoContinueWatching() = runBlocking {
        val noPlayback = InstanceCapabilities(listOf("profile.media.read"), listOf("Library"))
        val part = repository(client(), noPlayback).refreshContinue() as HomePart.Continue
        assertTrue(part.cards.isEmpty())
    }

    @Test
    fun anOlderServerKeepsTheConfiguredShelvesAndTheirHiddenState() = runBlocking {
        val shelves = listOf(TvHomeShelfV1(5, false), TvHomeShelfV1(4, false), TvHomeShelfV1(1, true), TvHomeShelfV1(9, false))
        val parts = repository(client(rows = null, shelves = shelves)).load().toList()
        assertEquals(HomeLayout.Shelves(listOf(5, 4)), parts.filterIsInstance<HomePart.Layout>().single().layout)
    }

    @Test
    fun withoutLibraryRightsNothingIsAskedAndTheViewerIsToldSo() = runBlocking {
        val none = InstanceCapabilities(emptyList(), listOf("Library"))
        val parts = repository(client(), none).load().toList()
        assertEquals(listOf<HomePart>(HomePart.Failed(HomePart.Source.Library, HomeError.NotAllowed)), parts)
    }

    @Test
    fun aRevokedDeviceIsReportedAsUnauthorized() = runBlocking {
        val revoked = object : TvCatalogV1Client by client() {
            override suspend fun tvHome(): List<TvHomeRowV1>? = throw AppApiException(401, "unauthorized", "key", null, "no")
        }
        val parts = repository(revoked).load().toList()
        assertTrue(parts.contains(HomePart.Failed(HomePart.Source.Layout, HomeError.Unauthorized)))
        assertFalse(parts.any { it is HomePart.Layout })
    }
}
