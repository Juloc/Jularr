package de.juloc.jularr.core.app.request

import de.juloc.jularr.core.api.catalog.TvCatalogV1Client
import de.juloc.jularr.core.api.catalog.TvOwnRequestV1
import de.juloc.jularr.core.app.media.Answer
import de.juloc.jularr.core.app.media.MediaTypes
import de.juloc.jularr.core.app.media.Rights
import de.juloc.jularr.core.app.media.TitleFormat
import de.juloc.jularr.core.app.media.ask
import kotlinx.coroutines.async
import kotlinx.coroutines.awaitAll
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.sync.Semaphore
import kotlinx.coroutines.sync.withPermit
import java.time.Instant
import java.time.format.DateTimeParseException

/** [titles] are the rows' cards; [byWork] also holds the state of a title only its page asked about. */
data class RequestsState(val titles: List<RequestedTitle> = emptyList(), val byWork: Map<Long, Request> = emptyMap())

/**
 * The profile's requests, shared by all pages of the account: what was asked for and where each stands. Nothing runs by
 * itself; a page on screen calls [watch].
 */
class RequestsStore(
    private val api: TvCatalogV1Client,
    private val rights: () -> Rights,
    private val now: () -> Instant = Instant::now,
) {
    private val mutable = MutableStateFlow(RequestsState())
    val state: StateFlow<RequestsState> = mutable.asStateFlow()

    /** Reads once, then asks again only while something is searched or loaded, until the caller cancels. */
    suspend fun watch() {
        refresh()
        state.map { s -> s.byWork.values.any { it.inProgress } }.distinctUntilChanged().collectLatest { active ->
            while (active) {
                delay(REQUEST_POLL_MS)
                poll()
            }
        }
    }

    /** The whole list again; what is shown stays when the server does not answer. */
    suspend fun refresh() {
        if (!rights().canReadRequests) return
        val items = ask { api.ownRequests(page = 1, pageSize = PAGE_SIZE) }.valueOrNull() ?: return
        val known = mutable.value.byWork
        val gate = Semaphore(PARALLEL)
        val next = coroutineScope {
            items.filter(::listed).distinctBy { it.workId }.map { item ->
                async { gate.withPermit { titleOf(item, known[item.workId]) } }
            }.awaitAll().filterNotNull()
        }
        mutable.update { RequestsState(next, it.byWork + next.associate { t -> t.workId to t.request }) }
    }

    /** Where one title's request stands; null when there is none. A failed answer changes nothing. */
    suspend fun read(workId: Long): Answer<Request?> {
        if (!rights().canReadRequests) return Answer.Ok(null)
        val answer = ask { api.requestState(workId)?.toRequest() }
        if (answer is Answer.Ok) put(workId, answer.value)
        return answer
    }

    suspend fun request(workId: Long, localeId: Long): Boolean =
        change(workId) { check(api.requestWork(workId, localeId) > 0) }

    /** Nothing was found in the searched language: the same request, in another one. */
    suspend fun loadInLanguage(workId: Long, language: String): Boolean = change(workId) {
        check(api.updateRequest(idOf(workId), language = language))
    }

    /** Nothing was found anywhere: keep searching and tell the viewer. */
    suspend fun keepSearching(workId: Long): Boolean = change(workId) {
        check(api.updateRequest(idOf(workId), keepSearching = true))
    }

    suspend fun withdraw(workId: Long): Boolean {
        val done = ask { check(api.withdrawRequest(idOf(workId))) } is Answer.Ok
        if (done) put(workId, null)
        return done
    }

    private fun idOf(workId: Long): Long = checkNotNull(mutable.value.byWork[workId]) { "No request to change." }.id

    private suspend fun change(workId: Long, send: suspend () -> Unit): Boolean {
        if (ask(send) !is Answer.Ok) return false
        read(workId)
        refresh()
        return true
    }

    private suspend fun poll() {
        mutable.value.byWork.filterValues { it.inProgress }.keys.forEach { read(it) }
    }

    private fun put(workId: Long, request: Request?) = mutable.update { state ->
        if (request == null) {
            RequestsState(state.titles.filterNot { it.workId == workId }, state.byWork - workId)
        } else {
            RequestsState(
                state.titles.map { if (it.workId == workId) it.copy(request = request) else it },
                state.byWork + (workId to request),
            )
        }
    }

    /** Video titles only; a rejected or cancelled one is gone, a finished one stays for two weeks. */
    private fun listed(item: TvOwnRequestV1): Boolean = MediaTypes.isVideo(item.mediaTypeId) &&
        item.requestStatusTypeId != REJECTED && item.requestStatusTypeId != CANCELLED &&
        (item.requestStatusTypeId != COMPLETED || isRecent(item.changedAt))

    private fun isRecent(time: String): Boolean = try {
        Instant.parse(time).isAfter(now().minusSeconds(DONE_SECONDS))
    } catch (_: DateTimeParseException) {
        false
    }

    private suspend fun titleOf(item: TvOwnRequestV1, known: Request?): RequestedTitle? {
        val request = when (item.requestStatusTypeId) {
            OPEN -> Request(item.id, RequestKind.Approval)
            COMPLETED -> Request(item.id, RequestKind.Done)
            else -> ask { api.requestState(item.workId)?.toRequest() }.valueOrNull() ?: known ?: return null
        }
        return RequestedTitle(item.workId, item.title, item.posterUrl, TitleFormat.of(item.mediaTypeId, item.mediaSubtypeId), request)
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
