package de.juloc.jularr.phone.session

import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import de.juloc.jularr.core.app.details.DetailsRepository
import de.juloc.jularr.core.app.media.Watchlist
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
    private val scope: CoroutineScope,
) {
    var menu by mutableStateOf<MenuTitle?>(null)
        private set
    var failed by mutableStateOf(false)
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
        scope.launch { watchlist.load(title.workId) }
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

    fun fail() {
        failed = true
        clearing?.cancel()
        clearing = scope.launch {
            delay(MESSAGE_MILLIS)
            failed = false
        }
    }

    private companion object {
        const val MESSAGE_MILLIS = 4_000L
    }
}
