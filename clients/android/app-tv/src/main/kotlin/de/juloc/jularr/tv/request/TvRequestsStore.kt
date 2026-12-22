package de.juloc.jularr.tv.request

import de.juloc.jularr.core.api.AppApiException
import de.juloc.jularr.core.api.catalog.TvCatalogV1Client
import de.juloc.jularr.core.api.catalog.TvOwnRequestV1
import de.juloc.jularr.core.model.InstanceCapabilities
import de.juloc.jularr.tv.TvV1LegacyUiModels
import de.juloc.jularr.tv.home.HomeCard
import de.juloc.jularr.tv.home.HomeFormat
import de.juloc.jularr.tv.home.HomeTarget
import de.juloc.jularr.tv.home.workId
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.async
import kotlinx.coroutines.awaitAll
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.flow.receiveAsFlow
import kotlinx.coroutines.sync.Semaphore
import kotlinx.coroutines.sync.withPermit
import org.json.JSONException
import java.io.IOException
import java.time.Instant
import java.time.format.DateTimeParseException

/**
 * The profile's requests as cards, shared by Home and Favorites: the server's request list, and for the running ones where
 * each stands. Nothing runs by itself; a page on screen calls [watch].
 */
internal class TvRequestsStore(
    private val api: TvCatalogV1Client,
    capabilities: InstanceCapabilities,
    private val now: () -> Instant = Instant::now,
) {
    private val canRead = capabilities.hasModule("Requests") && capabilities.hasPermission("profile.requests.read")
    private val mutableCards = MutableStateFlow<List<HomeCard>>(emptyList())
    private val readyEvents = Channel<HomeCard>(Channel.CONFLATED)

    val cards: StateFlow<List<HomeCard>> = mutableCards.asStateFlow()

    /** A title that was on its way and is there now. */
    val ready: Flow<HomeCard> = readyEvents.receiveAsFlow()

    /** Reads once, then asks again only while something is searched or loaded, until the caller cancels. */
    suspend fun watch() {
        refresh()
        cards.map { list -> list.any { it.request?.inProgress == true } }.distinctUntilChanged().collectLatest { active ->
            while (active) {
                delay(REQUEST_POLL_MS)
                poll()
            }
        }
    }

    /** The whole list again; what is shown stays when the server does not answer. */
    suspend fun refresh() {
        if (!canRead) return
        val items = quietly { api.ownRequests(page = 1, pageSize = PAGE_SIZE) } ?: return
        val shown = mutableCards.value.associateBy { it.target.workId() }
        val gate = Semaphore(PARALLEL)
        val next = coroutineScope {
            items.filter(::listed).distinctBy { it.workId }.map { item ->
                async {
                    gate.withPermit { cardOf(item, shown[item.workId]) }
                }
            }.awaitAll().filterNotNull()
        }
        publish(next)
    }

    private suspend fun poll() {
        val next = mutableCards.value.mapNotNull { card ->
            if (card.request?.inProgress != true) return@mapNotNull card
            val workId = card.target.workId() ?: return@mapNotNull card
            val answer = quietly { listOf(api.requestState(workId)?.toRequest()) } ?: return@mapNotNull card
            answer.single()?.let { card.with(it) }
        }
        publish(next)
    }

    private fun publish(next: List<HomeCard>) {
        val before = mutableCards.value.associateBy { it.key }
        next.forEach { card ->
            val old = before[card.key]?.request?.kind
            if (card.request?.kind == TvRequestKind.Done && old != null && old != TvRequestKind.Done) readyEvents.trySend(card)
        }
        mutableCards.value = next
    }

    /** Video titles only; a rejected or cancelled one is gone, a finished one stays for two weeks. */
    private fun listed(item: TvOwnRequestV1): Boolean = TvV1LegacyUiModels.isVideo(item.mediaTypeId) &&
        item.requestStatusTypeId != REJECTED && item.requestStatusTypeId != CANCELLED &&
        (item.requestStatusTypeId != COMPLETED || isRecent(item.changedAt))

    private fun isRecent(time: String): Boolean = try {
        Instant.parse(time).isAfter(now().minusSeconds(DONE_SECONDS))
    } catch (_: DateTimeParseException) {
        false
    }

    private suspend fun cardOf(item: TvOwnRequestV1, known: HomeCard?): HomeCard? {
        val request = when (item.requestStatusTypeId) {
            OPEN -> TvRequest(item.id, TvRequestKind.Approval)
            COMPLETED -> TvRequest(item.id, TvRequestKind.Done)
            else -> quietly { listOf(api.requestState(item.workId)?.toRequest()) }?.single() ?: known?.request ?: return null
        }
        return HomeCard(
            key = "request:${item.workId}",
            title = item.title,
            imageUrl = item.posterUrl,
            backdropUrl = null,
            overview = null,
            year = null,
            rating = null,
            format = HomeFormat.of(item.mediaTypeId, item.mediaSubtypeId),
            inLibrary = false,
            target = HomeTarget.Work(item.workId),
        ).with(request)
    }

    private fun HomeCard.with(request: TvRequest) =
        copy(request = request, mark = requestMark(request), inLibrary = request.kind == TvRequestKind.Done)

    private suspend fun <T> quietly(block: suspend () -> T): T? = try {
        block()
    } catch (cancel: CancellationException) {
        throw cancel
    } catch (_: AppApiException) {
        null
    } catch (_: IOException) {
        null
    } catch (_: JSONException) {
        null
    } catch (_: IllegalStateException) {
        null
    }

    private companion object {
        const val PAGE_SIZE = 25
        const val PARALLEL = 4
        const val OPEN = 1
        const val COMPLETED = 6
        const val REJECTED = 7
        const val CANCELLED = 9
        const val DONE_SECONDS = 14L * 24 * 60 * 60
    }
}
