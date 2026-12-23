package de.juloc.jularr.phone.details

import de.juloc.jularr.core.app.details.DetailsPart
import de.juloc.jularr.core.app.details.DetailsRepository
import de.juloc.jularr.core.app.details.DetailsState
import de.juloc.jularr.core.app.details.MainAction
import de.juloc.jularr.core.app.details.action
import de.juloc.jularr.core.app.details.requestLocale
import de.juloc.jularr.core.app.details.with
import de.juloc.jularr.core.app.media.Rights
import de.juloc.jularr.core.app.request.RequestKind
import de.juloc.jularr.core.app.request.RequestsStore
import de.juloc.jularr.phone.session.TitleActions
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch

/** One title's page. Every part loads at the same time and is folded into one state as it arrives. */
internal class DetailsViewModel(
    private val workId: Long,
    private val repository: DetailsRepository,
    val requests: RequestsStore,
    private val titles: TitleActions,
    rights: () -> Rights,
) {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    private val mutable = MutableStateFlow(
        rights().let { DetailsState(canRemember = it.canRemember, canRequest = it.canRequest, canPlay = it.canPlay) },
    )
    val state: StateFlow<DetailsState> = mutable.asStateFlow()
    private var loadJob: Job? = null
    private var refreshJob: Job? = null
    private var shown = false

    init {
        scope.launch {
            requests.state.map { it.byWork[workId] }.distinctUntilChanged().collect { request ->
                val before = mutable.value.own
                // A finished request brings the files with it, so the page never shows "load" between the two.
                if (request?.kind == RequestKind.Done && before != null && before.kind != RequestKind.Done) reloadAll()
                apply(DetailsPart.Own(request))
            }
        }
        load()
    }

    fun retry() = load()

    /** Called whenever the page is shown again: progress and files may have changed, so they are asked for quietly. */
    fun onShown() {
        if (!shown) {
            shown = true
            return
        }
        if (loadJob?.isActive == true) return
        val kind = mutable.value.head?.kind ?: return load()
        refreshJob?.cancel()
        refreshJob = scope.launch {
            requests.read(workId)
            repository.refreshFiles(workId, kind).forEach(::apply)
        }
    }

    fun retryPeople() {
        mutable.update { it.copy(peopleFailed = false) }
        scope.launch { apply(repository.people(workId)) }
    }

    fun chooseSeason(number: Int) = mutable.update { it.copy(chosenSeason = number) }

    fun chooseLocale(id: Long) = mutable.update { it.copy(chosenLocale = id) }

    /** The viewer left the page, or playback has started. */
    fun stopWaiting() = mutable.update { it.copy(playWhenReady = false) }

    /** Asks for the title in the chosen language; [andPlay] starts it as soon as there are files. */
    fun request(andPlay: Boolean) {
        val now = mutable.value
        val locale = requestLocale(now.locales, now.chosenLocale, now.languages) ?: return titles.fail()
        if (andPlay) mutable.update { it.copy(playWhenReady = true) }
        change {
            val done = requests.request(workId, locale.id)
            if (done) mutable.update { it.copy(head = it.head?.copy(requested = true)) }
            done
        }
    }

    fun loadInLanguage(language: String) = change { requests.loadInLanguage(workId, language) }

    fun notifyWhenFound() {
        if (mutable.value.own?.keptSearching != false) return
        change { requests.keepSearching(workId) }
    }

    fun cancelRequest() = change {
        val done = requests.withdraw(workId)
        if (done) {
            mutable.update { it.copy(head = it.head?.copy(requested = false), playWhenReady = false) }
            reloadAll()
        }
        done
    }

    fun close() = scope.cancel()

    private fun change(send: suspend () -> Boolean) {
        val now = mutable.value
        if (now.head == null || !now.canRequest || now.sending) return
        mutable.update { it.copy(sending = true) }
        scope.launch {
            val done = send()
            mutable.update { it.copy(sending = false, playWhenReady = it.playWhenReady && done) }
            if (!done) titles.fail()
        }
    }

    private fun load() {
        loadJob?.cancel()
        mutable.update { if (it.head == null) it.copy(loading = true, error = null) else it }
        loadJob = scope.launch {
            launch { requests.read(workId) }
            repository.load(workId).collect(::apply)
            mutable.update { it.copy(loading = false) }
        }
    }

    private fun reloadAll() {
        val kind = mutable.value.head?.kind ?: return
        scope.launch { repository.refreshAll(workId, kind).forEach(::apply) }
    }

    private fun apply(part: DetailsPart) {
        mutable.update { it.with(part) }
        if (part is DetailsPart.Head) titles.noteRemembered(workId, part.head.remembered)
        val now = mutable.value
        if (now.playWhenReady && (now.action == MainAction.Play || now.action == MainAction.Resume)) {
            stopWaiting()
            titles.play(workId, now.play?.asset)
        }
    }
}
