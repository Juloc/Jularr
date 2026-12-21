package de.juloc.jularr.tv.home

import de.juloc.jularr.tv.TvJsonFiles
import de.juloc.jularr.tv.tvAccountKey
import de.juloc.jularr.core.api.AppApiException
import de.juloc.jularr.core.api.DeviceTokenStore
import de.juloc.jularr.core.api.catalog.HttpTvCatalogV1Client
import de.juloc.jularr.core.api.catalog.TvCatalogV1Client
import de.juloc.jularr.core.api.catalog.TvCatalogV1Filters
import de.juloc.jularr.core.api.catalog.TvContinueItemV1
import de.juloc.jularr.core.api.catalog.TvDiscoverScopeV1
import de.juloc.jularr.core.api.catalog.TvHomeRowV1
import de.juloc.jularr.core.api.catalog.TvPageV1
import de.juloc.jularr.core.api.catalog.TvWorkCardV1
import de.juloc.jularr.core.model.InstanceCapabilities
import de.juloc.jularr.tv.TvContentFilter
import de.juloc.jularr.tv.TvV1ClientFlow
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withTimeout
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File
import java.io.IOException
import java.nio.file.Files

class HomeViewModelTest {
    private val granted = InstanceCapabilities(
        permissions = listOf("profile.media.read", "profile.playback"),
        modules = listOf("Library", "Playback"),
    )
    private val fallback = HttpTvCatalogV1Client("http://127.0.0.1:1", DeviceTokenStore("test-token"))
    private val directory: File = Files.createTempDirectory("home-vm").toFile()
    private val store = HomeSnapshotStore(TvJsonFiles(directory))
    private val key = tvAccountKey("https://jularr.example", "slot-1")
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Unconfined)

    @After
    fun tearDown() = scope.cancel()

    private fun viewModel(client: TvCatalogV1Client) = HomeViewModel(
        repository = HomeRepository(client, TvV1ClientFlow(client, granted), granted),
        snapshots = store,
        accountKey = key,
        io = Dispatchers.Unconfined,
        scope = scope,
    )

    private fun client(
        gate: CompletableDeferred<Unit>? = null,
        library: suspend () -> List<TvWorkCardV1> = { listOf(workCard(701)) },
        continueItems: suspend () -> List<TvContinueItemV1> = { listOf(continueItem(9002)) },
    ) = object : TvCatalogV1Client by fallback {
        override suspend fun libraryFiltered(
            page: Int, pageSize: Int, filters: TvCatalogV1Filters, query: String?, sortTypeId: Int?,
        ): TvPageV1<TvWorkCardV1> {
            gate?.await()
            return TvPageV1(library(), page, pageSize)
        }
        override suspend fun continueWatching(): List<TvContinueItemV1> {
            gate?.await()
            return continueItems()
        }
        override suspend fun tvHome(): List<TvHomeRowV1> {
            gate?.await()
            return listOf(
                TvHomeRowV1("continue", "Weiter", null, null),
                TvHomeRowV1("series", "Serien", null, null),
                TvHomeRowV1("movies", "Filme", null, null),
            )
        }
        override suspend fun discoverScopes(): List<TvDiscoverScopeV1> = emptyList()
    }

    private suspend fun HomeViewModel.until(condition: (HomeUiState) -> Boolean): HomeUiState =
        withTimeout(10_000) { state.first(condition) }

    private fun titles(state: HomeUiState) = state.rows.flatMap { row -> row.cards.map { it.title } }

    private val oldHome = HomeData(
        layout = HomeLayout.Server(listOf(HomeServerRow("series", "Serien", null, null))),
        library = listOf(cardOf(1, title = "Old")),
    )

    @Test
    fun theSnapshotShowsFirstAndFreshDataReplacesIt() = runBlocking {
        store.write(key, oldHome)
        val gate = CompletableDeferred<Unit>()
        val model = viewModel(client(gate))
        val first = model.until { it.rows.isNotEmpty() }
        assertEquals(listOf("Old"), titles(first))
        assertTrue(first.loading)
        gate.complete(Unit)
        val fresh = model.until { !it.loading }
        assertEquals(listOf("Episode 9002", "Work 701"), titles(fresh))
        assertNull(fresh.error)
        assertEquals("Work 701", store.read(key)!!.library.single().title)
    }

    @Test
    fun withoutASnapshotNothingShowsUntilTheServerAnswers() = runBlocking {
        val gate = CompletableDeferred<Unit>()
        val model = viewModel(client(gate))
        assertTrue(model.state.value.rows.isEmpty())
        assertTrue(model.state.value.loading)
        gate.complete(Unit)
        assertEquals(listOf("Episode 9002", "Work 701"), titles(model.until { !it.loading }))
    }

    @Test
    fun aFailureWithoutASnapshotShowsTheErrorAndTheRowsThatDidLoad() = runBlocking {
        val model = viewModel(client(library = { throw AppApiException(503, "down", "key", null, "down") }))
        val state = model.until { !it.loading }
        assertEquals(HomeError.Api("down", 503), state.error)
        assertEquals(listOf("Episode 9002"), titles(state))
        assertNull(store.read(key))
    }

    @Test
    fun aFailureWithASnapshotKeepsTheSnapshotOnScreenAndOnDisk() = runBlocking {
        store.write(key, oldHome)
        val model = viewModel(client(library = { throw IOException("offline") }))
        val state = model.until { !it.loading }
        assertEquals(HomeError.Other("offline"), state.error)
        assertEquals(listOf("Old", "Episode 9002").sorted(), titles(state).sorted())
        assertEquals("Old", store.read(key)!!.library.single().title)
    }

    @Test
    fun aRevokedDeviceIsAnnouncedOnce() = runBlocking {
        val model = viewModel(client(library = { throw AppApiException(401, "unauthorized", "key", null, "no") }))
        withTimeout(10_000) { model.unauthorized.first() }
        assertTrue(model.state.value.error == null)
    }

    @Test
    fun theFilterRebuildsTheRowsAtOnce() = runBlocking {
        val model = viewModel(client(library = { listOf(workCard(701), workCard(702, mediaType = 1)) }))
        model.until { !it.loading }
        model.setFilter(TvContentFilter.MOVIES)
        assertEquals(listOf("Work 702"), titles(model.state.value))
        assertEquals(TvContentFilter.MOVIES, model.state.value.filter)
    }

    @Test
    fun forgetDeletesTheSnapshotAndStopsWriting() = runBlocking {
        val gate = CompletableDeferred<Unit>()
        store.write(key, oldHome)
        val model = viewModel(client(gate))
        model.forget()
        gate.complete(Unit)
        assertNull(store.read(key))
        assertEquals(0, directory.list()!!.size)
    }

    @Test
    fun aQuietContinueRefreshWritesTheSnapshotAgain() = runBlocking {
        var assetId = 9002L
        val model = viewModel(client(continueItems = { listOf(continueItem(assetId)) }))
        model.until { !it.loading }
        assetId = 9003L
        model.onShown()
        model.until { state -> titles(state).contains("Episode 9003") }
        assertEquals("Episode 9003", store.read(key)!!.continueItems.single().title)
    }
}
