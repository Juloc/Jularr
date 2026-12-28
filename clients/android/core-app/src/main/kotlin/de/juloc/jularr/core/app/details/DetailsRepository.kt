package de.juloc.jularr.core.app.details

import de.juloc.jularr.core.api.catalog.TvCatalogV1Client
import de.juloc.jularr.core.api.catalog.TvWorkDetailsV1
import de.juloc.jularr.core.api.catalog.TvWorkEpisodeV1
import de.juloc.jularr.core.app.media.Answer
import de.juloc.jularr.core.app.media.Languages
import de.juloc.jularr.core.app.media.LoadError
import de.juloc.jularr.core.app.media.MediaTypes
import de.juloc.jularr.core.app.media.Rights
import de.juloc.jularr.core.app.media.TitleFormat
import de.juloc.jularr.core.app.media.ask
import kotlinx.coroutines.async
import kotlinx.coroutines.awaitAll
import kotlinx.coroutines.channels.ProducerScope
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.channelFlow
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Semaphore
import kotlinx.coroutines.sync.withPermit
import java.math.BigDecimal

/** The data layer of a title's page: asks the server, nothing else. Every part loads on its own. */
class DetailsRepository(
    private val api: TvCatalogV1Client,
    private val rights: () -> Rights,
    private val languages: suspend () -> Languages,
) {
    fun load(workId: Long): Flow<DetailsPart> = channelFlow {
        if (!rights().canRead) {
            send(DetailsPart.HeadFailed(LoadError.NotAllowed))
            return@channelFlow
        }
        launch { resume(workId)?.let { send(it) } }
        launch { wantedLanguages()?.let { send(it) } }
        if (rights().canRequest) launch { locales()?.let { send(it) } }
        launch { loadWork(workId) }
    }

    /** A title without details takes them from its catalog first; then head, people and related titles load side by side. */
    private suspend fun ProducerScope<DetailsPart>.loadWork(workId: Long) {
        val opened = ask { api.openWork(workId) }
        if (opened is Answer.Ok && opened.value) return send(DetailsPart.HeadFailed(LoadError.Unavailable))
        if (opened is Answer.Failed) return send(DetailsPart.HeadFailed(opened.error))
        launch { send(people(workId)) }
        if (rights().canRelate) launch { related(workId)?.let { send(it) } }
        val head = head(workId)
        send(head)
        if (head !is DetailsPart.Head) return
        if (head.head.kind == DetailsKind.SERIES) launch { editions(workId)?.let { send(it) } }
        files(workId, head.head.kind)?.let { send(it) }
    }

    /** Only what "play" needs, for a title started from a card: the choice is the same as on its page. */
    suspend fun toPlay(workId: Long): DetailsState = coroutineScope {
        val wanted = async { wantedLanguages() }
        val head = head(workId)
        val files = if (head is DetailsPart.Head) refreshFiles(workId, head.head.kind) else emptyList()
        (listOfNotNull(head, wanted.await()) + files).fold(DetailsState(canPlay = rights().canPlay)) { s, p -> s.with(p) }
    }

    /** Only what asking for a title needs, for a card's menu: the rules are the same as on its page. */
    suspend fun toRequest(workId: Long): DetailsState = coroutineScope {
        if (!rights().canRequest) return@coroutineScope DetailsState()
        val wanted = async { wantedLanguages() }
        val offered = async { locales() }
        val opened = ask { api.openWork(workId) }
        val head = if (opened is Answer.Ok && !opened.value) head(workId) else null
        listOfNotNull(head, wanted.await(), offered.await()).fold(DetailsState(canRequest = true)) { s, p -> s.with(p) }
    }

    /** What changes while the viewer was elsewhere: where they stopped, and the files. */
    suspend fun refreshFiles(workId: Long, kind: DetailsKind): List<DetailsPart> =
        listOfNotNull(resume(workId), files(workId, kind))

    /** The head and the files, read again: what a finished or withdrawn request changes. */
    suspend fun refreshAll(workId: Long, kind: DetailsKind): List<DetailsPart> =
        listOf(head(workId)).filterIsInstance<DetailsPart.Head>() + refreshFiles(workId, kind)

    private suspend fun files(workId: Long, kind: DetailsKind): DetailsPart? =
        if (kind == DetailsKind.MOVIE) editions(workId) else seasons(workId)

    private suspend fun head(workId: Long): DetailsPart {
        val answer = ask { api.work(workId) }
        return when (answer) {
            is Answer.Failed -> DetailsPart.HeadFailed(answer.error)
            is Answer.Ok ->
                if (MediaTypes.isVideo(answer.value.mediaTypeId)) DetailsPart.Head(headOf(answer.value))
                else DetailsPart.HeadFailed(LoadError.Unavailable)
        }
    }

    private suspend fun wantedLanguages(): DetailsPart? = ask { DetailsPart.SetLanguages(languages()) }.valueOrNull()

    private fun headOf(work: TvWorkDetailsV1): DetailsHead {
        val format = TitleFormat.of(work.mediaTypeId, work.mediaSubtypeId)
        return DetailsHead(
            workId = work.id,
            title = work.canonicalTitle,
            overview = work.overview?.takeIf { it.isNotBlank() },
            backdropUrl = work.backdropUrl ?: work.posterUrl,
            posterUrl = work.posterUrl,
            year = work.releaseYear,
            rating = work.rating?.takeIf { it > 0 },
            kind = if (format.isMovie) DetailsKind.MOVIE else DetailsKind.SERIES,
            anime = work.mediaSubtypeId == MediaTypes.ANIME,
            seemsAvailable = work.availableUnits > 0 || work.availabilityStateId in AVAILABLE_STATES,
            requestable = work.isRequestable,
            requested = work.requestStatusTypeId in OPEN_REQUESTS,
            remembered = work.isWatchlisted,
        )
    }

    private suspend fun resume(workId: Long): DetailsPart? = ask {
        val item = if (rights().canPlay) {
            api.continueWatching().firstOrNull { it.workId == workId && it.mediaAssetTypeId == VIDEO_ASSET && it.positionMs > 0 }
        } else null
        DetailsPart.Resume(
            item?.let {
                val left = minutesLeft(it.positionMs, it.durationMs)
                DetailsResume(it.mediaAssetId, it.parentUnitNumber?.plain(), it.unitNumber?.plain(), left)
            },
        )
    }.valueOrNull()

    private suspend fun seasons(workId: Long): DetailsPart? = ask {
        val gate = Semaphore(PARALLEL_SEASONS)
        val seasons = api.seasons(workId)
        val loaded = coroutineScope {
            seasons.map { season -> async { gate.withPermit { season.seasonNumber to api.episodes(workId, season.seasonNumber) } } }.awaitAll()
        }
        DetailsPart.Seasons(loaded.map { (number, episodes) -> DetailsSeason(number, episodes.map(::episodeOf)) }.filter { it.episodes.isNotEmpty() })
    }.valueOrNull()

    private suspend fun editions(workId: Long): DetailsPart? = ask {
        val page = api.availability(workId, page = 1, pageSize = PAGE_SIZE)
        DetailsPart.Editions(
            page.items.filter { it.playableMediaAssetId() != null }
                .map { DetailsEdition(it.id, it.height, it.audioLanguages, it.subtitleLanguages, it.sizeBytes) },
        )
    }.valueOrNull()

    suspend fun people(workId: Long): DetailsPart = ask<DetailsPart> {
        DetailsPart.People(
            api.credits(workId).distinctBy { it.personId }.map {
                DetailsPerson(it.personId, it.name, it.credit?.takeIf { line -> line.isNotBlank() }, it.imageUrl, it.personRoleId)
            },
        )
    }.valueOrNull() ?: DetailsPart.PeopleFailed

    private suspend fun related(workId: Long): DetailsPart? = ask {
        DetailsPart.Related(
            api.relations(workId).filter { MediaTypes.isVideo(it.mediaTypeId) }.distinctBy { it.relatedWorkId }
                .map { DetailsRelated(it.relatedWorkId, it.title, it.posterUrl, it.availabilityStateId in AVAILABLE_STATES) },
        )
    }.valueOrNull()

    private suspend fun locales(): DetailsPart? = ask {
        DetailsPart.Locales(api.requestLocales().filter { it.id > 0 && it.locale.isNotBlank() }.map { DetailsLocale(it.id, it.locale, it.name) })
    }.valueOrNull()

    private fun episodeOf(episode: TvWorkEpisodeV1): DetailsEpisode {
        val position = episode.resumePositionMs
        val total = episode.durationMs
        val started = !episode.isCompleted && position != null && total != null && position > 0 && total > 0
        return DetailsEpisode(
            id = episode.id,
            season = episode.seasonNumber,
            number = episode.number,
            title = episode.title?.takeIf { it.isNotBlank() },
            imageUrl = episode.imageUrl,
            runtimeMinutes = episode.runtimeMinutes?.takeIf { it > 0 },
            mediaAssetId = episode.playableMediaAssetId(),
            progress = if (started) (position.toFloat() / total).coerceIn(0f, 1f) else null,
            minutesLeft = if (started) minutesLeft(position, total) else null,
            completed = episode.isCompleted,
        )
    }

    private fun minutesLeft(position: Long, total: Long?): Long? =
        total?.takeIf { it > position }?.let { (it - position) / MS_PER_MINUTE }?.takeIf { it > 0 }

    private fun BigDecimal.plain(): String = stripTrailingZeros().toPlainString()

    private companion object {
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
