package de.juloc.jularr.phone.session

import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import de.juloc.jularr.core.app.details.DetailsPart
import de.juloc.jularr.core.app.details.DetailsRepository
import de.juloc.jularr.core.app.details.DetailsState
import de.juloc.jularr.core.app.details.MainAction
import de.juloc.jularr.core.app.details.action
import de.juloc.jularr.core.app.details.oneTapLocale
import de.juloc.jularr.core.app.details.with
import de.juloc.jularr.core.app.media.Answer
import de.juloc.jularr.core.app.media.Watchlist
import de.juloc.jularr.core.app.request.RequestsStore
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.receiveAsFlow
import kotlinx.coroutines.launch

/** What the card menu shows about a title. [assetId] is set for a title to continue. */
internal data class MenuTitle(
    val workId: Long,
    val title: String,
    val subtitle: String?,
    val imageUrl: String?,
    val wide: Boolean,
    val playable: Boolean,
    val assetId: Long? = null,
    /** Only for the continue row. */
    val onRemove: (() -> Unit)? = null,
)

internal sealed interface TitleEvent {
    data class Play(val assetId: Long, val workId: Long) : TitleEvent
    data class Details(val workId: Long) : TitleEvent
}

/** What every page of the account can do with a title: play it, open it, remember it, show its menu, say that it failed. */
internal class TitleActions(
    private val watchlist: Watchlist,
    private val details: DetailsRepository,
    private val requests: RequestsStore,
    private val scope: CoroutineScope,
) {
    var menu by mutableStateOf<MenuTitle?>(null)
        private set
    var failed by mutableStateOf(false)
        private set
    /** A title was just asked for from its menu. */
    var asked by mutableStateOf(false)
        private set
    /** Set while the open menu's title can be asked for. */
    var loadable by mutableStateOf<DetailsState?>(null)
        private set
    val remembered = watchlist.state

    private val channel = Channel<TitleEvent>(Channel.BUFFERED)
    val events = channel.receiveAsFlow()
    private var playing: Job? = null
    private var clearing: Job? = null

    /** Without an [assetId] the same choice as on the title's page decides which file starts. */
    fun play(workId: Long, assetId: Long? = null) {
        if (assetId != null) {
            channel.trySend(TitleEvent.Play(assetId, workId))
            return
        }
        if (playing?.isActive == true) return
        playing = scope.launch {
            val state = details.toPlay(workId)
            val asset = state.play?.asset
            when {
                asset != null && state.canPlay -> channel.trySend(TitleEvent.Play(asset, workId))
                state.head != null -> channel.trySend(TitleEvent.Details(workId))
                else -> fail()
            }
        }
    }

    fun openDetails(workId: Long) {
        channel.trySend(TitleEvent.Details(workId))
    }

    fun openMenu(title: MenuTitle) {
        menu = title
        loadable = null
        scope.launch { watchlist.load(title.workId) }
        if (!title.playable) scope.launch { offerLoad(title.workId) }
    }

    private suspend fun offerLoad(workId: Long) {
        val state = details.toRequest(workId)
        val own = requests.read(workId) as? Answer.Ok ?: return
        val known = state.with(DetailsPart.Own(own.value))
        if (menu?.workId == workId && known.action == MainAction.Request) loadable = known
    }

    /** Asks for the title of [state]; where the viewer has to choose a language, its page opens instead. */
    fun load(state: DetailsState) {
        val workId = state.head?.workId ?: return
        val locale = oneTapLocale(state.locales, state.languages) ?: return openDetails(workId)
        scope.launch {
            if (requests.request(workId, locale.id)) show(failure = false) else fail()
        }
    }

    fun closeMenu() {
        menu = null
    }

    fun noteRemembered(workId: Long, value: Boolean) = watchlist.note(workId, value)

    fun loadRemembered(workId: Long) {
        scope.launch { watchlist.load(workId) }
    }

    fun toggleRemembered(workId: Long) {
        scope.launch { if (!watchlist.toggle(workId)) fail() }
    }

    /** A tap on a cover's heart. */
    fun tapHeart(workId: Long) {
        scope.launch { if (!watchlist.tap(workId)) fail() }
    }

    fun fail() = show(failure = true)

    private fun show(failure: Boolean) {
        failed = failure
        asked = !failure
        clearing?.cancel()
        clearing = scope.launch {
            delay(MESSAGE_MILLIS)
            failed = false
            asked = false
        }
    }

    private companion object {
        const val MESSAGE_MILLIS = 4_000L
    }
}
