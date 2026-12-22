package de.juloc.jularr.tv.details

import de.juloc.jularr.tv.TvPlaybackSaves
import de.juloc.jularr.tv.request.REQUEST_POLL_MS
import de.juloc.jularr.tv.request.TvRequestKind
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.flow.receiveAsFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch

/**
 * One title's page. Every part is loaded at the same time and folded into one state as it arrives, so the head can show before
 * the episodes are there. It stays alive while the viewer goes to the player or a person and back.
 */
internal class DetailsViewModel(
    private val workId: Long,
    private val repository: DetailsRepository,
    private val scope: CoroutineScope,
) {
    private val mutableState = MutableStateFlow(
        DetailsState(canRemember = repository.canRemember, canRequest = repository.canRequest, canPlay = repository.canPlay),
    )
    private val unauthorizedEvents = Channel<Unit>(Channel.CONFLATED)
    private var loadJob: Job? = null
    private var refreshJob: Job? = null
    private var actionJob: Job? = null
    private var loaded = false
    private var closed = false

    val state: StateFlow<DetailsState> = mutableState.asStateFlow()

    /** Fires once when the server no longer accepts this device. */
    val unauthorized: Flow<Unit> = unauthorizedEvents.receiveAsFlow()

    init {
        load()
    }

    fun retry() = load()

    /** Called whenever the page is shown again: progress and files may have changed, so they are asked for quietly. */
    fun onShown() {
        if (loadJob?.isActive == true || closed) return
        if (!loaded || mutableState.value.head == null) load() else refresh()
    }

    fun chooseSeason(number: Int) = mutableState.update { it.copy(chosenSeason = number) }

    fun chooseLocale(id: Long) = mutableState.update { it.copy(chosenLocale = id) }

    fun toggleRemembered() {
        val head = mutableState.value.head ?: return
        if (!mutableState.value.canRemember || actionJob?.isActive == true || closed) return
        actionJob = scope.launch { apply(repository.setRemembered(workId, !head.remembered)) }
    }

    /** Asks for the title in the chosen language; once asked, the button says where it stands. */
    fun request() {
        val now = mutableState.value
        val locale = requestLocale(now.locales, now.chosenLocale, now.languages) ?: return
        if (now.requested && now.own == null) return
        change { repository.request(workId, locale.id) }
    }

    /** Nothing was found in the searched language: the same request, in another one. */
    fun loadInLanguage(language: String) {
        val own = mutableState.value.own ?: return
        change { repository.loadInLanguage(own.id, language) }
    }

    /** Nothing was found anywhere: keep searching and tell the viewer. */
    fun notifyWhenFound() {
        val own = mutableState.value.own ?: return
        if (own.keptSearching) return
        change { repository.keepSearching(own.id) }
    }

    fun cancelRequest() {
        val own = mutableState.value.own ?: return
        change { repository.withdraw(own.id) }
    }

    fun playWhenReady() = mutableState.update { it.copy(playWhenReady = true) }

    /** The viewer left the page, or playback has started. */
    fun stopWaiting() = mutableState.update { it.copy(playWhenReady = false) }

    /**
     * Keeps a running request up to date until the caller cancels it: every few seconds while something is searched or
     * loaded, not at all otherwise. The page runs it only while it is on screen.
     */
    suspend fun watchRequest() {
        state.map { it.own?.inProgress == true }.distinctUntilChanged().collectLatest { active ->
            while (active) {
                delay(REQUEST_POLL_MS)
                refreshRequest()
            }
        }
    }

    /** A finished request brings the files with it, so the page never shows "load" between the two. */
    private suspend fun refreshRequest() {
        val part = repository.requestState(workId)
        if (part !is DetailsPart.State) {
            apply(part)
            return
        }
        val kind = mutableState.value.head?.kind
        val finished = part.request?.kind == TvRequestKind.Done && mutableState.value.own?.kind != TvRequestKind.Done
        if (finished && kind != null) repository.refreshAll(workId, kind).forEach(::apply)
        apply(part)
    }

    private fun change(send: suspend () -> DetailsPart) {
        val now = mutableState.value
        if (now.head == null || !now.canRequest || now.request == DetailsRequestPhase.Sending || closed) return
        mutableState.update { it.copy(request = DetailsRequestPhase.Sending) }
        actionJob = scope.launch {
            val answer = send()
            if (answer is DetailsPart.Failed) {
                mutableState.update { it.copy(request = DetailsRequestPhase.Failed) }
                if (answer.error == DetailsError.Unauthorized) unauthorizedEvents.trySend(Unit)
                return@launch
            }
            mutableState.update { it.copy(request = if (answer is DetailsPart.Requested) DetailsRequestPhase.Sent else DetailsRequestPhase.Idle) }
            apply(answer)
            refreshRequest()
            // The work record says whether it may be asked for again.
            if (answer is DetailsPart.Withdrawn) mutableState.value.head?.kind?.let { kind -> repository.refreshAll(workId, kind).forEach(::apply) }
        }
    }

    fun close() {
        closed = true
        loadJob?.cancel()
        refreshJob?.cancel()
        actionJob?.cancel()
    }

    private fun load() {
        loadJob?.cancel()
        mutableState.update { if (it.head == null) it.copy(loading = true, error = null) else it }
        loadJob = scope.launch {
            TvPlaybackSaves.await()
            repository.load(workId).collect(::apply)
            loaded = true
            mutableState.update { it.copy(loading = false) }
        }
    }

    private fun refresh() {
        refreshJob?.cancel()
        val kind = mutableState.value.head?.kind ?: return
        refreshJob = scope.launch {
            TvPlaybackSaves.await()
            refreshRequest()
            repository.refreshFiles(workId, kind).forEach(::apply)
        }
    }

    private fun apply(part: DetailsPart) {
        if (part is DetailsPart.Failed && part.error == DetailsError.Unauthorized) unauthorizedEvents.trySend(Unit)
        mutableState.update { it.with(part) }
    }
}
