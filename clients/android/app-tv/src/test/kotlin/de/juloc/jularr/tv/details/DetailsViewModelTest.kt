package de.juloc.jularr.tv.details

import de.juloc.jularr.core.api.DeviceTokenStore
import de.juloc.jularr.core.api.catalog.HttpTvCatalogV1Client
import de.juloc.jularr.core.api.catalog.TvCatalogV1Client
import de.juloc.jularr.core.api.catalog.TvContinueItemV1
import de.juloc.jularr.core.api.catalog.TvPageV1
import de.juloc.jularr.core.api.catalog.TvRequestLocaleV1
import de.juloc.jularr.core.api.catalog.TvWorkAvailabilityV1
import de.juloc.jularr.core.api.catalog.TvWorkCreditV1
import de.juloc.jularr.core.api.catalog.TvWorkDetailsV1
import de.juloc.jularr.core.api.catalog.TvWorkEpisodeV1
import de.juloc.jularr.core.api.catalog.TvWorkRelationV1
import de.juloc.jularr.core.api.catalog.TvWorkSeasonV1
import de.juloc.jularr.core.model.InstanceCapabilities
import de.juloc.jularr.tv.TvCardMark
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
import java.io.IOException
import java.math.BigDecimal

class DetailsViewModelTest {
    private val granted = InstanceCapabilities(
        permissions = listOf("profile.media.read", "profile.playback", "profile.requests.update", "profile.watchlist.update"),
        modules = listOf("Library", "Playback", "Requests", "Franchises"),
    )
    private val fallback = HttpTvCatalogV1Client("http://127.0.0.1:1", DeviceTokenStore("test-token"))
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Unconfined)

    @After
    fun tearDown() = scope.cancel()

    private fun work(mediaType: Int = 2, requestable: Boolean = false, units: Int = 2, requestStatus: Int? = null) = TvWorkDetailsV1(
        id = 7, mediaTypeId = mediaType, mediaSubtypeId = null, canonicalTitle = "Title", isWatchlisted = false, releaseYear = 2026,
        overview = "About", posterUrl = null, backdropUrl = "/b.jpg", plexUrl = null, platforms = emptyList(), franchiseId = null,
        franchiseName = null, isRequestable = requestable, requestStatusTypeId = requestStatus, runtimeMinutes = 100, genres = null,
        trailerKey = null, studio = null, availabilityStateId = if (units > 0) 1 else 3, availableUnits = units, monitoredUnits = 2,
        progressStateId = 1, progressPercent = 0, rating = 8.0, ratingSource = null, originalTitle = null, releasedOn = null,
        originalLanguage = null, franchisePosition = null,
    )

    private fun apiEpisode(id: Long, season: Int, asset: Long?, completed: Boolean = false) = TvWorkEpisodeV1(
        id = id, seasonNumber = season, number = BigDecimal(id), title = "E$id", overview = null, imageUrl = null, runtimeMinutes = 24,
        releasedOn = null, mediaAssetId = asset, resumePositionMs = null, durationMs = null, isCompleted = completed, mediaStateTypeId = 3,
        isUpcoming = false, groupName = null,
    )

    private fun seasonOf(number: Int) = TvWorkSeasonV1(number.toLong(), number, null, null, null, 2, 2, 0)

    private fun continueItem(asset: Long) = TvContinueItemV1(
        workId = 7, mediaAssetId = asset, mediaAssetTypeId = 1, mediaTypeId = 2, mediaSubtypeId = null, title = "Title", releaseYear = null,
        posterUrl = null, workUnitTypeId = null, unitNumber = BigDecimal("4"), parentUnitNumber = BigDecimal("2"), positionMs = 600_000,
        durationMs = 1_500_000, progression = null,
    )

    private fun client(
        gate: CompletableDeferred<Unit>? = null,
        files: Boolean = true,
        work: TvWorkDetailsV1 = work(),
        episodes: Map<Int, List<TvWorkEpisodeV1>> = mapOf(1 to listOf(apiEpisode(1, 1, 1001, completed = true), apiEpisode(2, 1, 1002)), 2 to listOf(apiEpisode(3, 2, 1003))),
        continueItems: List<TvContinueItemV1> = emptyList(),
        onRequest: (Long) -> Long = { 55 },
        relatedTitles: suspend () -> List<TvWorkRelationV1> = { emptyList() },
    ) = object : TvCatalogV1Client by fallback {
        override suspend fun openWork(workId: Long): Boolean = false
        override suspend fun work(workId: Long): TvWorkDetailsV1 {
            gate?.await()
            return work
        }
        override suspend fun seasons(workId: Long) = episodes.keys.map(::seasonOf)
        override suspend fun episodes(workId: Long, seasonNumber: Int) = episodes.getValue(seasonNumber)
        override suspend fun availability(workId: Long, page: Int, pageSize: Int) = TvPageV1(
            if (files) listOf(fileOf(500, 1080), fileOf(501, 720)) else emptyList(), page, pageSize,
        )
        override suspend fun credits(workId: Long) = listOf(
            TvWorkCreditV1(1, "A", 1, "Hero", null), TvWorkCreditV1(1, "A", 3, null, null), TvWorkCreditV1(2, "B", 3, null, null),
        )
        override suspend fun relations(workId: Long) = relatedTitles()
        override suspend fun continueWatching() = continueItems
        override suspend fun requestLocales() = listOf(TvRequestLocaleV1(1, "en-US", "English"), TvRequestLocaleV1(2, "de-DE", "Deutsch"))
        override suspend fun requestWork(workId: Long, localeId: Long): Long = onRequest(localeId)
        override suspend fun setWatchlisted(workId: Long, isWatchlisted: Boolean) = true
    }

    private fun fileOf(id: Long, height: Int) = TvWorkAvailabilityV1(
        id = id, workVersionId = 1, workEditionId = 1, workUnitId = null, mediaAssetTypeId = 1, workUnitTypeId = null, unitNumber = null,
        parentUnitNumber = null, fileCount = 1, sizeBytes = 100, durationMs = null, isAvailable = true, height = height,
        audioLanguages = listOf("ger"), subtitleLanguages = emptyList(), resumePositionMs = null, isCompleted = false, isEmulated = false,
        groupName = null, unitTitle = null, hasProgress = false, platformName = null, unitImageUrl = null, discNumber = null,
    )

    private fun model(client: TvCatalogV1Client) = DetailsViewModel(7, DetailsRepository(client, granted), scope)

    private suspend fun DetailsViewModel.until(condition: (DetailsState) -> Boolean): DetailsState = withTimeout(10_000) { state.first(condition) }

    @Test
    fun theHeadShowsAsSoonAsTheWorkIsThereAndTheSeasonsFillInAfterIt() = runBlocking {
        val gate = CompletableDeferred<Unit>()
        val model = model(client(gate))
        assertNull(model.state.value.head)
        assertTrue(model.state.value.loading)
        gate.complete(Unit)
        val state = model.until { it.seasons != null }
        assertEquals("Title", state.head?.title)
        assertEquals(DetailsKind.SERIES, state.head?.kind)
        assertEquals(listOf(1, 2), state.seasons?.map { it.number })
        assertEquals(listOf("A", "B"), state.people.map { it.name })
        assertEquals("Hero", state.people.first().line)
    }

    @Test
    fun playingASeriesStartsTheFirstUnwatchedEpisodeOrTheOneInContinueWatching() = runBlocking {
        val plain = model(client()).until { it.play != null }
        assertEquals(2L, (plain.play as DetailsPlay.Episode).episode.id)
        assertEquals(DetailsMainAction.Play, plain.action)

        val resumed = model(client(continueItems = listOf(continueItem(1003)))).until { it.play != null && it.resume != null }
        assertEquals(3L, (resumed.play as DetailsPlay.Episode).episode.id)
        assertEquals(DetailsMainAction.Resume, resumed.action)
        assertEquals(15L, resumed.resume?.minutesLeft)
        assertEquals("2", resumed.resume?.season)
        assertEquals("4", resumed.resume?.episode)
    }

    @Test
    fun aFilmPlaysItsBestFileAndTheFilesAreTheVersions() = runBlocking {
        val state = model(client(work = work(mediaType = 1))).until { it.editions != null }
        assertEquals(DetailsKind.MOVIE, state.head?.kind)
        assertEquals(DetailsPlay.Movie(500, false), state.play)
        assertEquals(listOf(500L, 501L), state.editions?.map { it.assetId })
        assertEquals(TvCardMark.None, state.mark)
    }

    @Test
    fun aMissingTitleRequestsInTheChosenLanguageAndThenSaysRequested() = runBlocking {
        var askedFor = -1L
        val model = model(client(files = false, work = work(mediaType = 1, requestable = true, units = 0), onRequest = { askedFor = it; 55 }))
        // The files are not there, so the page is a request page until the answer says otherwise.
        val ready = model.until { it.locales.isNotEmpty() && it.editions != null && it.head != null }
        assertEquals(DetailsMainAction.Request, ready.action)
        assertEquals(TvCardMark.Download, ready.mark)
        model.chooseLocale(1)
        model.request()
        val done = model.until { it.request == DetailsRequestPhase.Sent }
        assertEquals(1L, askedFor)
        assertEquals(DetailsMainAction.Requested, done.action)
    }

    @Test
    fun aFailedRequestKeepsTheButtonSoItCanBeTriedAgain() = runBlocking {
        val model = model(client(files = false, work = work(mediaType = 1, requestable = true, units = 0), onRequest = { throw IOException("down") }))
        model.until { it.locales.isNotEmpty() && it.editions != null }
        model.request()
        val failed = model.until { it.request == DetailsRequestPhase.Failed }
        assertEquals(DetailsMainAction.Request, failed.action)
    }

    @Test
    fun anOpenRequestOfTheViewerShowsAsRequestedAtOnce() = runBlocking {
        val state = model(client(files = false, work = work(mediaType = 1, requestable = false, units = 0, requestStatus = 3))).until { it.editions != null }
        assertEquals(DetailsMainAction.Requested, state.action)
    }

    @Test
    fun anExtraThatFailsLeavesTheRestOfThePageAlone() = runBlocking {
        val state = model(client(relatedTitles = { throw IOException("down") })).until { it.play != null && it.people.isNotEmpty() }
        assertTrue(state.related.isEmpty())
        assertNull(state.error)
    }

    @Test
    fun relatedTitlesKeepOnlyVideoAndKnowIfTheyAreThere() = runBlocking {
        val related = listOf(
            TvWorkRelationV1(8, 2, 2, null, "Sequel", 2027, null, 1, 1, 1),
            TvWorkRelationV1(9, 2, 5, null, "Book", 2027, null, 3, 0, 0),
            TvWorkRelationV1(10, 9, 1, null, "Film", null, null, 3, 0, 0),
            TvWorkRelationV1(8, 9, 2, null, "Sequel again", 2027, null, 1, 1, 1),
        )
        val state = model(client(relatedTitles = { related })).until { it.related.isNotEmpty() }
        assertEquals(listOf("Sequel", "Film"), state.related.map { it.title })
        assertEquals(listOf(true, false), state.related.map { it.available })
    }

    @Test
    fun playOnACardStartsTheNextEpisodeAndResumesTheRunningOne() = runBlocking {
        val next = DetailsRepository(client(), granted).toPlay(7).play as DetailsPlay.Episode
        assertEquals(1002L to false, next.episode.mediaAssetId to next.resuming)
        val running = DetailsRepository(client(continueItems = listOf(continueItem(1003))), granted).toPlay(7).play as DetailsPlay.Episode
        assertEquals(1003L to true, running.episode.mediaAssetId to running.resuming)
    }

    @Test
    fun playOnACardWithoutAFileStartsNothing() = runBlocking {
        assertEquals(DetailsPlay.Nothing, DetailsRepository(client(files = false, work = work(mediaType = 1, units = 0)), granted).toPlay(7).play)
    }

    @Test
    fun aTitleThatCannotBeLoadedShowsAnErrorAndRetryLoadsAgain() = runBlocking {
        var fail = true
        val base = client()
        val flaky = object : TvCatalogV1Client by base {
            override suspend fun work(workId: Long): TvWorkDetailsV1 = if (fail) throw IOException("down") else base.work(workId)
        }
        val model = model(flaky)
        assertEquals(DetailsError.Unreachable, model.until { it.error != null }.error)
        fail = false
        model.retry()
        assertEquals("Title", model.until { it.head != null }.head?.title)
        assertNull(model.state.value.error)
    }
}
