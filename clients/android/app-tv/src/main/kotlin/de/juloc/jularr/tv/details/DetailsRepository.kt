package de.juloc.jularr.tv.details

import de.juloc.jularr.core.api.AppApiException
import de.juloc.jularr.core.api.catalog.TvCatalogV1Client
import de.juloc.jularr.core.api.catalog.TvWorkDetailsV1
import de.juloc.jularr.core.api.catalog.TvWorkEpisodeV1
import de.juloc.jularr.core.model.InstanceCapabilities
import de.juloc.jularr.tv.TvLanguages
import de.juloc.jularr.tv.TvV1LegacyUiModels
import de.juloc.jularr.tv.request.TvRequest
import de.juloc.jularr.tv.request.toRequest
import de.juloc.jularr.tv.home.HomeFormat
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.async
import kotlinx.coroutines.awaitAll
import kotlinx.coroutines.channels.ProducerScope
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.channelFlow
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Semaphore
import kotlinx.coroutines.sync.withPermit
import org.json.JSONException
import java.io.IOException
import java.math.BigDecimal

/** One piece of the page as it arrives from the server. Everything but the head is an extra: when it fails, the page stays as it is. */
internal sealed interface DetailsPart {
    enum class Source(val essential: Boolean) { Head(true), Seasons(false), Editions(false), Resume(false), People(false), Related(false), Locales(false), Languages(false), Remember(false), Request(false), State(false) }

    data class Head(val head: DetailsHead) : DetailsPart
    data class Seasons(val seasons: List<DetailsSeason>) : DetailsPart
    data class Editions(val editions: List<DetailsEdition>, val more: Boolean) : DetailsPart
    data class Resume(val resume: DetailsResume?) : DetailsPart
    data class People(val people: List<DetailsPerson>) : DetailsPart
    data class Related(val related: List<DetailsRelated>) : DetailsPart
    data class Locales(val locales: List<DetailsLocale>) : DetailsPart
    data class Languages(val languages: TvLanguages) : DetailsPart
    data class Remembered(val remembered: Boolean) : DetailsPart
    data class State(val request: TvRequest?) : DetailsPart
    data object Withdrawn : DetailsPart
    data object Opened : DetailsPart
    data object Requested : DetailsPart
    data class Failed(val source: Source, val error: DetailsError) : DetailsPart
}

/** The data layer of the page: asks the server, nothing else. Every part loads on its own, so one failing part never hides another. */
internal class DetailsRepository(
    private val api: TvCatalogV1Client,
    private val capabilities: InstanceCapabilities,
    /** The viewer's wanted languages; null where the app cannot ask. */
    private val languages: (suspend () -> TvLanguages)? = null,
) {
    private val canRead = capabilities.hasModule("Library") && capabilities.hasPermission("profile.media.read")
    val canRemember = capabilities.hasModule("Library") && capabilities.hasPermission("profile.watchlist.update")
    val canRequest = capabilities.hasModule("Requests") && capabilities.hasPermission("profile.requests.update")
    private val canReadRequests = capabilities.hasModule("Requests") && capabilities.hasPermission("profile.requests.read")
    val canPlay = capabilities.hasModule("Playback") && capabilities.hasPermission("profile.playback")
    private val canRelate = capabilities.hasModule("Franchises")

    fun load(workId: Long): Flow<DetailsPart> = channelFlow {
        if (!canRead) {
            send(DetailsPart.Failed(DetailsPart.Source.Head, DetailsError.NotAllowed))
            return@channelFlow
        }
        launch { send(resume(workId)) }
        if (languages != null) launch { send(wantedLanguages()) }
        if (canRequest) launch { send(locales()) }
        if (canReadRequests) launch { send(requestState(workId)) }
        launch { loadWork(workId) }
    }

    /** A title without details takes them from its catalog first; then head, people and related titles load side by side. */
    private suspend fun ProducerScope<DetailsPart>.loadWork(workId: Long) {
        val unavailable = settle(DetailsPart.Source.Head) { if (api.openWork(workId)) DetailsPart.Failed(DetailsPart.Source.Head, DetailsError.Unavailable) else DetailsPart.Opened }
        if (unavailable is DetailsPart.Failed) return send(unavailable)
        launch { send(people(workId)) }
        if (canRelate) launch { send(related(workId)) }
        val head = head(workId)
        send(head)
        if (head !is DetailsPart.Head) return
        if (head.head.kind == DetailsKind.MOVIE) send(editions(workId)) else send(seasons(workId))
    }

    /** Only what "play" needs, for a title that is started from a card: the choice is the same as on its page. */
    suspend fun toPlay(workId: Long): DetailsState = coroutineScope {
        val wanted = async { wantedLanguages() }
        val head = head(workId)
        val files = if (head is DetailsPart.Head) refreshFiles(workId, head.head.kind) else emptyList()
        (listOf(head, wanted.await()) + files).fold(DetailsState(canPlay = canPlay)) { state, part -> state.with(part) }
    }

    suspend fun refreshFiles(workId: Long, kind: DetailsKind): List<DetailsPart> =
        listOf(resume(workId), if (kind == DetailsKind.MOVIE) editions(workId) else seasons(workId))

    /** Where the profile's request stands; a part of kind [DetailsPart.State] with null when there is none. */
    suspend fun requestState(workId: Long): DetailsPart = settle(DetailsPart.Source.State) {
        DetailsPart.State(if (canReadRequests) api.requestState(workId)?.toRequest() else null)
    }

    /** The head and the files, read again: what a finished request changes. */
    suspend fun refreshAll(workId: Long, kind: DetailsKind): List<DetailsPart> = listOf(head(workId)) + refreshFiles(workId, kind)

    suspend fun loadInLanguage(requestId: Long, language: String): DetailsPart = settle(DetailsPart.Source.Request) {
        check(api.updateRequest(requestId, language = language)) { "The server did not confirm the change." }
        DetailsPart.Requested
    }

    suspend fun keepSearching(requestId: Long): DetailsPart = settle(DetailsPart.Source.Request) {
        check(api.updateRequest(requestId, keepSearching = true)) { "The server did not confirm the change." }
        DetailsPart.Requested
    }

    suspend fun withdraw(requestId: Long): DetailsPart = settle(DetailsPart.Source.Request) {
        check(api.withdrawRequest(requestId)) { "The server did not take the request back." }
        DetailsPart.Withdrawn
    }

    /** Asks for a title from outside its page: in the language that matches the viewer's, else the first. */
    suspend fun requestDefault(workId: Long): DetailsPart {
        val part = locales()
        val known = (part as? DetailsPart.Locales)?.locales ?: return part
        val wanted = (wantedLanguages() as? DetailsPart.Languages)?.languages
        val locale = requestLocale(known, null, wanted) ?: return DetailsPart.Failed(DetailsPart.Source.Request, DetailsError.Unreachable)
        return request(workId, locale.id)
    }

    suspend fun setRemembered(workId: Long, remembered: Boolean): DetailsPart = settle(DetailsPart.Source.Remember) {
        check(api.setWatchlisted(workId, remembered)) { "The server did not confirm the change." }
        DetailsPart.Remembered(remembered)
    }

    suspend fun request(workId: Long, localeId: Long): DetailsPart = settle(DetailsPart.Source.Request) {
        check(api.requestWork(workId, localeId) > 0) { "The server did not confirm the request." }
        DetailsPart.Requested
    }

    private suspend fun head(workId: Long): DetailsPart = settle(DetailsPart.Source.Head) {
        val work = api.work(workId)
        if (!TvV1LegacyUiModels.isVideo(work.mediaTypeId)) {
            DetailsPart.Failed(DetailsPart.Source.Head, DetailsError.Unavailable)
        } else DetailsPart.Head(headOf(work))
    }

    private suspend fun wantedLanguages(): DetailsPart = settle(DetailsPart.Source.Languages) {
        languages?.let { ask -> DetailsPart.Languages(ask()) } ?: DetailsPart.Opened
    }

    private fun headOf(work: TvWorkDetailsV1) = DetailsHead(
        workId = work.id,
        title = work.canonicalTitle,
        overview = work.overview?.takeIf { it.isNotBlank() },
        backdropUrl = work.backdropUrl ?: work.posterUrl,
        year = work.releaseYear,
        rating = work.rating?.takeIf { it > 0 },
        runtimeMinutes = work.runtimeMinutes?.takeIf { it > 0 },
        kind = if (HomeFormat.of(work.mediaTypeId, work.mediaSubtypeId).isMovie) DetailsKind.MOVIE else DetailsKind.SERIES,
        seemsAvailable = work.availableUnits > 0 || work.availabilityStateId in AVAILABLE_STATES,
        requestable = work.isRequestable,
        requested = work.requestStatusTypeId in OPEN_REQUESTS,
        remembered = work.isWatchlisted,
    )

    private suspend fun resume(workId: Long): DetailsPart = settle(DetailsPart.Source.Resume) {
        val item = if (canPlay) {
            api.continueWatching().firstOrNull { it.workId == workId && it.mediaAssetTypeId == VIDEO_ASSET && it.positionMs > 0 }
        } else null
        DetailsPart.Resume(
            item?.let {
                val left = it.durationMs?.takeIf { total -> total > it.positionMs }?.let { total -> (total - it.positionMs) / MS_PER_MINUTE }
                DetailsResume(it.mediaAssetId, it.parentUnitNumber?.plain(), it.unitNumber?.plain(), left?.takeIf { minutes -> minutes > 0 })
            },
        )
    }

    private suspend fun seasons(workId: Long): DetailsPart = settle(DetailsPart.Source.Seasons) {
        val gate = Semaphore(PARALLEL_SEASONS)
        val seasons = api.seasons(workId)
        val loaded = coroutineScope {
            seasons.map { season -> async { gate.withPermit { season.seasonNumber to api.episodes(workId, season.seasonNumber) } } }.awaitAll()
        }
        DetailsPart.Seasons(loaded.map { (number, episodes) -> DetailsSeason(number, episodes.map(::episodeOf)) }.filter { it.episodes.isNotEmpty() })
    }

    private suspend fun editions(workId: Long): DetailsPart = settle(DetailsPart.Source.Editions) {
        val page = api.availability(workId, page = 1, pageSize = PAGE_SIZE)
        DetailsPart.Editions(
            page.items.filter { it.playableMediaAssetId() != null }
                .map { DetailsEdition(it.id, it.height, it.audioLanguages, it.subtitleLanguages, it.sizeBytes) },
            more = page.items.size == PAGE_SIZE,
        )
    }

    private suspend fun people(workId: Long): DetailsPart = settle(DetailsPart.Source.People) {
        DetailsPart.People(
            api.credits(workId).distinctBy { it.personId }.map { DetailsPerson(it.personId, it.name, it.credit?.takeIf { line -> line.isNotBlank() }, it.imageUrl, it.personRoleId) },
        )
    }

    private suspend fun related(workId: Long): DetailsPart = settle(DetailsPart.Source.Related) {
        DetailsPart.Related(
            api.relations(workId).filter { TvV1LegacyUiModels.isVideo(it.mediaTypeId) }.distinctBy { it.relatedWorkId }
                .map { DetailsRelated(it.relatedWorkId, it.title, it.posterUrl, it.releaseYear, it.availabilityStateId in AVAILABLE_STATES) },
        )
    }

    private suspend fun locales(): DetailsPart = settle(DetailsPart.Source.Locales) {
        DetailsPart.Locales(api.requestLocales().filter { it.id > 0 && it.locale.isNotBlank() }.map { DetailsLocale(it.id, it.locale, it.name) })
    }

    private fun episodeOf(episode: TvWorkEpisodeV1): DetailsEpisode {
        val position = episode.resumePositionMs
        val total = episode.durationMs
        val progress = if (!episode.isCompleted && position != null && total != null && position > 0 && total > 0) {
            (position.toFloat() / total).coerceIn(0f, 1f)
        } else null
        return DetailsEpisode(
            id = episode.id,
            season = episode.seasonNumber,
            number = episode.number,
            title = episode.title?.takeIf { it.isNotBlank() },
            imageUrl = episode.imageUrl,
            runtimeMinutes = episode.runtimeMinutes?.takeIf { it > 0 },
            mediaAssetId = episode.playableMediaAssetId(),
            progress = progress,
            completed = episode.isCompleted,
        )
    }

    private suspend fun settle(source: DetailsPart.Source, block: suspend () -> DetailsPart): DetailsPart = try {
        block()
    } catch (cancel: CancellationException) {
        throw cancel
    } catch (failure: AppApiException) {
        DetailsPart.Failed(source, if (failure.statusCode == UNAUTHORIZED) DetailsError.Unauthorized else DetailsError.Unreachable)
    } catch (_: IOException) {
        DetailsPart.Failed(source, DetailsError.Unreachable)
    } catch (_: JSONException) {
        DetailsPart.Failed(source, DetailsError.Unreachable)
    } catch (_: IllegalStateException) {
        DetailsPart.Failed(source, DetailsError.Unreachable)
    } catch (_: IllegalArgumentException) {
        DetailsPart.Failed(source, DetailsError.Unreachable)
    }

    private fun BigDecimal.plain(): String = stripTrailingZeros().toPlainString()

    private companion object {
        const val UNAUTHORIZED = 401
        const val VIDEO_ASSET = 1
        const val PAGE_SIZE = 100
        const val PARALLEL_SEASONS = 4
        const val MS_PER_MINUTE = 60_000L

        /** MediaAvailabilityState: 1 available, 2 partial. */
        val AVAILABLE_STATES = setOf<Int?>(1, 2)

        /** AcquisitionRequestStatusType 1 to 5: open, approved, searching, downloading, importing. */
        val OPEN_REQUESTS = setOf<Int?>(1, 2, 3, 4, 5)
    }
}
