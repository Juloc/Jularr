package de.juloc.jularr.tv.home

import de.juloc.jularr.tv.TvJsonFiles
import de.juloc.jularr.tv.tvAccountKey
import de.juloc.jularr.core.api.AppApiException
import de.juloc.jularr.core.api.DeviceTokenStore
import de.juloc.jularr.core.api.catalog.HttpTvCatalogV1Client
import de.juloc.jularr.core.api.catalog.TvCatalogV1Client
import de.juloc.jularr.core.api.catalog.TvCatalogV1Filters
import de.juloc.jularr.core.api.catalog.TvContinueItemV1
import de.juloc.jularr.core.api.catalog.TvDiscoverItemV1
import de.juloc.jularr.core.api.catalog.TvDiscoverScopeV1
import de.juloc.jularr.core.api.catalog.TvDiscoverTasteShelfV1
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
import kotlinx.coroutines.delay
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

    private fun viewModel(client: TvCatalogV1Client, preloaded: HomeSnapshotPreload? = null) = HomeViewModel(
        repository = HomeRepository(client, TvV1ClientFlow(client, granted), granted),
        snapshots = store,
        accountKey = key,
        io = Dispatchers.Unconfined,
        scope = scope,
        preloaded = preloaded,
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

    /** The snapshot is written after the state says loading is over, on another thread, so tests wait for it. */
    private suspend fun snapshotWhere(condition: (HomeData) -> Boolean): HomeData = withTimeout(10_000) {
        var found = store.read(key)?.takeIf(condition)
        while (found == null) {
            delay(10)
            found = store.read(key)?.takeIf(condition)
        }
        found
    }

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
        assertEquals("Work 701", snapshotWhere { it.library.singleOrNull()?.title == "Work 701" }.library.single().title)
    }

    @Test
    fun aSnapshotTheStartAlreadyReadShowsAtOnceAndTheFileIsNotReadAgain() = runBlocking {
        store.write(key, oldHome.copy(library = listOf(cardOf(1, title = "On disk"))))
        val gate = CompletableDeferred<Unit>()
        val model = viewModel(client(gate), HomeSnapshotPreload(key, oldHome))
        assertEquals(listOf("Old"), titles(model.state.value))
        gate.complete(Unit)
        assertEquals(listOf("Episode 9002", "Work 701"), titles(model.until { !it.loading }))
    }

    @Test
    fun aSnapshotOfAnotherAccountIsNotShown() = runBlocking {
        val gate = CompletableDeferred<Unit>()
        val model = viewModel(client(gate), HomeSnapshotPreload("other", oldHome))
        assertTrue(model.state.value.rows.isEmpty())
        gate.complete(Unit)
        assertTrue(titles(model.until { !it.loading }).isNotEmpty())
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
        assertEquals(HomeError.Unreachable, state.error)
        assertEquals(listOf("Episode 9002"), titles(state))
        assertNull(store.read(key))
    }

    @Test
    fun aFailureWithASnapshotKeepsTheSnapshotOnScreenAndOnDisk() = runBlocking {
        store.write(key, oldHome)
        val model = viewModel(client(library = { throw IOException("offline") }))
        val state = model.until { !it.loading }
        assertEquals(HomeError.Unreachable, state.error)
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
    fun theHeroesStayWhenTheDataChangesAfterLoadingButFollowTheFilter() = runBlocking {
        fun item(id: Long, type: Int) = TvDiscoverItemV1(
            mediaTypeId = type, tmdbId = null, workId = id, title = "Pick $id", releaseYear = 2026, overview = "Story",
            posterUrl = "/p", backdropUrl = "/b", mediaStateTypeId = 3, plexUrl = null, rating = null, trailerKey = null,
        )
        var shelves = listOf(TvDiscoverTasteShelfV1(null, "movies", listOf(item(1, 1), item(2, 2)), emptyList()))
        val withTaste = object : TvCatalogV1Client by client() {
            override suspend fun discoverTaste(scopeSlugs: List<String>) = shelves
        }
        val model = viewModel(withTaste)
        val loaded = model.until { !it.loading }
        val first = loaded.heroes.map { it.title }
        assertEquals(listOf("Pick 1", "Pick 2"), first)
        shelves = listOf(TvDiscoverTasteShelfV1(null, "movies", listOf(item(3, 1)), emptyList()))
        model.onShown()
        assertEquals(first, model.state.value.heroes.map { it.title })
        model.setFilter(TvContentFilter.SERIES)
        assertEquals(listOf("Pick 2"), model.state.value.heroes.map { it.title })
    }

    @Test
    fun hidingAContinueTitleTakesItOutAtOnceAndKeepsTheSnapshotInStep() = runBlocking {
        var hidden: Long? = null
        val hiding = object : TvCatalogV1Client by client() {
            override suspend fun hideContinue(workId: Long): Boolean {
                hidden = workId
                return true
            }
        }
        val model = viewModel(hiding)
        model.until { !it.loading }
        assertTrue(titles(model.state.value).contains("Episode 9002"))
        model.hideContinue(9003)
        assertEquals(9003L, hidden)
        assertTrue(!titles(model.state.value).contains("Episode 9002"))
        assertTrue(snapshotWhere { it.continueItems.isEmpty() }.continueItems.isEmpty())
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
        snapshotWhere { it.continueItems.isNotEmpty() }
        assetId = 9003L
        model.onShown()
        model.until { state -> titles(state).contains("Episode 9003") }
        assertEquals("Episode 9003", snapshotWhere { it.continueItems.singleOrNull()?.title == "Episode 9003" }.continueItems.single().title)
    }
}
