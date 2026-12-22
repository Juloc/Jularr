package de.juloc.jularr.tv.details

import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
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

    /** Asks for the title in the chosen language; once asked, the button says so. */
    fun request() {
        val now = mutableState.value
        val locale = requestLocale(now.locales, now.chosenLocale, now.languages) ?: return
        if (now.head == null || !now.canRequest || now.request == DetailsRequestPhase.Sending || now.requested || closed) return
        mutableState.update { it.copy(request = DetailsRequestPhase.Sending) }
        actionJob = scope.launch {
            val answer = repository.request(workId, locale.id)
            mutableState.update { it.copy(request = if (answer is DetailsPart.Requested) DetailsRequestPhase.Sent else DetailsRequestPhase.Failed) }
            if (answer is DetailsPart.Failed && answer.error == DetailsError.Unauthorized) unauthorizedEvents.trySend(Unit)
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
            repository.load(workId).collect(::apply)
            loaded = true
            mutableState.update { it.copy(loading = false) }
        }
    }

    private fun refresh() {
        refreshJob?.cancel()
        val kind = mutableState.value.head?.kind ?: return
        refreshJob = scope.launch { repository.refreshFiles(workId, kind).forEach(::apply) }
    }

    private fun apply(part: DetailsPart) {
        if (part is DetailsPart.Failed && part.error == DetailsError.Unauthorized) unauthorizedEvents.trySend(Unit)
        mutableState.update { it.with(part) }
    }
}
