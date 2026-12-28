package de.juloc.jularr.phone.remote

import android.os.SystemClock
import androidx.annotation.StringRes
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import de.juloc.jularr.R
import de.juloc.jularr.core.api.AppApiException
import de.juloc.jularr.core.api.catalog.TvCatalogV1Client
import de.juloc.jularr.core.api.playbackextras.TvV1PlaybackExtrasClient
import de.juloc.jularr.core.api.remote.RemoteCommandV1
import de.juloc.jularr.core.api.remote.RemoteV1Client
import de.juloc.jularr.core.app.details.DetailsRepository
import de.juloc.jularr.core.app.remote.CommandQueue
import de.juloc.jularr.core.app.remote.RemoteSession
import de.juloc.jularr.core.app.remote.TV_NOT_ALLOWED_CODE
import de.juloc.jularr.core.app.remote.TextThrottle
import de.juloc.jularr.core.app.remote.awaitLaunch
import de.juloc.jularr.core.app.search.SearchRepository
import de.juloc.jularr.phone.player.PreviewSheets
import java.util.UUID
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch

/**
 * The one holder of an account's remote: the TVs, the followed state and everything sent to a TV. What is running ends with
 * the account; asking ends when the app leaves the front.
 */
internal class RemoteHolder(
    private val client: RemoteV1Client,
    private val catalog: TvCatalogV1Client,
    private val extras: TvV1PlaybackExtrasClient,
    private val details: DetailsRepository,
    val search: SearchRepository,
) {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    private val mutable = MutableStateFlow(RemoteSession())
    val session: StateFlow<RemoteSession> = mutable.asStateFlow()
    val hasTv = mutable.map { it.tvs.isNotEmpty() }.distinctUntilChanged()

    /** The picture of each work a TV played. */
    var pictures by mutableStateOf<Map<Long, String?>>(emptyMap())
        private set

    /** The short line that something did not work. */
    var notice by mutableStateOf<Int?>(null)
        private set
    var launching by mutableStateOf(false)
        private set

    private val commands = CommandQueue(scope, ::now, client::send) { tvId, code ->
        mutable.update { it.failed(tvId, code) }
        if (code == TV_NOT_ALLOWED_CODE) sayRefused(R.string.mobile_remote_turned_off)
    }
    private val typing = TextThrottle(scope, ::now) { send("text", text = it) }
    private var clearing: Job? = null
    private var asking: Job? = null

    fun now(): Long = SystemClock.elapsedRealtime()

    /** Keeps the list and the followed TV's state current until cancelled. */
    suspend fun runWhileShown() = coroutineScope {
        launch { keepTvs() }
        launch {
            mutable.map { it.followedId.takeIf { _ -> it.supported } }.distinctUntilChanged()
                .collectLatest { id -> if (id != null) follow(id) }
        }
    }

    /** The list at once, then every ten seconds while the app is on screen; more often while the steered TV takes no commands. */
    suspend fun keepTvs() {
        mutable.map { (it.pageOpen && it.blocked) to (it.playback?.state?.onPlayer == true) }.distinctUntilChanged()
            .collectLatest { (hurry, _) ->
                while (true) {
                    refresh()
                    delay(if (hurry) HURRY_MS else TVS_MS)
                }
            }
    }

    suspend fun refresh() {
        try {
            val tvs = client.tvs()
            mutable.update { it.withTvs(tvs) }
        } catch (cancel: CancellationException) {
            throw cancel
        } catch (failure: AppApiException) {
            // An older server has no remote: everything of it stays away.
            if (failure.statusCode == NOT_FOUND) mutable.update { it.withoutRemote() }
        } catch (_: Exception) {
            // What is known stays; the next round asks again.
        }
    }

    private suspend fun follow(tvId: String) {
        var failures = 0
        while (true) {
            val after = mutable.value.revisionOf(tvId)
            val asked = now()
            try {
                val state = client.state(tvId, after, WAIT_SECONDS)
                mutable.update { it.received(tvId, state, now()) }
                state.workId?.let(::loadPicture)
                failures = 0
                // A server that does not wait is not asked in a tight loop.
                if (state.revision == after && now() - asked < MIN_ROUND_MS) delay(MIN_ROUND_MS)
            } catch (cancel: CancellationException) {
                throw cancel
            } catch (_: Exception) {
                // One broken question, such as an old connection the server closed, is asked again before anything shows.
                if (failures == 0) {
                    delay(RETRY_MS)
                } else {
                    mutable.update { it.lost() }
                    delay(minOf(MIN_ROUND_MS shl (failures - 1), MAX_BACKOFF_MS))
                }
                failures = minOf(failures + 1, 5)
            }
        }
    }

    private fun loadPicture(workId: Long) {
        if (workId in pictures) return
        pictures = pictures + (workId to null)
        scope.launch {
            try {
                val work = catalog.work(workId)
                pictures = pictures + (workId to (work.backdropUrl ?: work.posterUrl))
            } catch (cancel: CancellationException) {
                throw cancel
            } catch (_: Exception) {
                pictures = pictures - workId
            }
        }
    }

    /** The preview pictures of a file; null where the server has none. */
    suspend fun previews(assetId: Long): PreviewSheets? = try {
        PreviewSheets(extras.trickplay(assetId)) { extras.trickplaySheet(assetId, it) }
    } catch (cancel: CancellationException) {
        throw cancel
    } catch (_: Exception) {
        null
    }

    /** Opens the remote for a TV; it is then the last steered one. */
    fun openPage(tvId: String) = mutable.update { it.open(tvId) }

    fun closePage() = mutable.update { it.close() }

    /** Sends to the followed TV without waiting for an answer. */
    fun send(type: String, key: String? = null, positionMs: Long? = null, trackKey: String? = null, text: String? = null) {
        val tvId = mutable.value.followedId ?: return
        val command = RemoteCommandV1(UUID.randomUUID().toString(), type, key, positionMs, trackKey, text)
        mutable.update { it.sent(tvId, command, now()) }
        commands.offer(tvId, command)
        // It may be open or allowed again: a press finds out at once.
        if (mutable.value.blocked && asking?.isActive != true) asking = scope.launch { refresh() }
    }

    fun type(text: String) = typing.typed(text.take(MAX_TEXT))

    fun submitText() {
        typing.flush()
        send("submitText")
    }

    /** Starts a file on a TV and opens the remote; [onStarted] runs once the server took the request. */
    fun playOn(tvId: String, assetId: Long, onStarted: () -> Unit = {}) {
        if (launching) return
        launching = true
        scope.launch {
            try {
                val launch = client.startLaunch(tvId, assetId)
                openPage(tvId)
                onStarted()
                if (awaitLaunch({ client.launch(launch) })) refresh() else say(R.string.mobile_remote_no_answer)
            } catch (cancel: CancellationException) {
                throw cancel
            } catch (failure: AppApiException) {
                mutable.update { it.failed(tvId, failure.code) }
                sayRefused(if (failure.code == TV_NOT_ALLOWED_CODE) R.string.mobile_remote_turned_off else R.string.mobile_remote_no_answer)
            } catch (_: Exception) {
                say(R.string.mobile_remote_no_answer)
            } finally {
                launching = false
            }
        }
    }

    /** A search result on the TV being steered: the same file the title's page would start. */
    fun playTitle(workId: Long, withoutFile: () -> Unit) {
        val tvId = mutable.value.followedId ?: return
        scope.launch {
            val asset = details.toPlay(workId).play?.asset
            if (asset == null) withoutFile() else playOn(tvId, asset)
        }
    }

    /** The open remote shows a TV that takes no commands as its state; saying it too would double it. */
    private fun sayRefused(@StringRes text: Int) {
        if (!mutable.value.let { it.pageOpen && it.blocked }) say(text)
    }

    private fun say(@StringRes text: Int) {
        notice = text
        clearing?.cancel()
        clearing = scope.launch {
            delay(NOTICE_MS)
            notice = null
        }
    }

    fun shutdown() = scope.cancel()

    private companion object {
        const val TVS_MS = 10_000L
        const val HURRY_MS = 5_000L
        const val WAIT_SECONDS = 25
        const val MIN_ROUND_MS = 1_000L
        const val RETRY_MS = 250L
        const val MAX_BACKOFF_MS = 15_000L
        const val NOTICE_MS = 4_000L
        const val MAX_TEXT = 200
        const val NOT_FOUND = 404
    }
}
