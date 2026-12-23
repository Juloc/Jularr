package de.juloc.jularr.phone.player

import android.content.Context
import android.os.SystemClock
import androidx.annotation.OptIn
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.media3.common.C
import androidx.media3.common.Player
import androidx.media3.common.util.UnstableApi
import androidx.media3.exoplayer.ExoPlayer
import de.juloc.jularr.core.api.AppApiException
import de.juloc.jularr.core.api.playback.TvPlaybackV1Plan
import de.juloc.jularr.core.api.tvlegacy.HttpTvV1LegacyFeaturesClient
import de.juloc.jularr.core.app.player.DeviceCodecs
import de.juloc.jularr.core.app.player.FallbackStep
import de.juloc.jularr.core.app.player.PlaybackFailure
import de.juloc.jularr.core.app.player.PlaybackFallback
import de.juloc.jularr.core.app.player.Tracks
import de.juloc.jularr.core.app.player.retryWhileStorageWaking
import de.juloc.jularr.core.app.storage.JsonFiles
import de.juloc.jularr.core.player.JularrMedia3Player
import de.juloc.jularr.phone.session.CurrentAccount
import de.juloc.jularr.phone.ui.PhoneSettings
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.delay
import kotlinx.coroutines.job
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import java.io.File

/**
 * Runs one server session at a time on one Media3 player: the server decides DirectPlay, remux or HLS and owns the progress.
 * A change of sound track, quality or audio sync starts a new session at the same second. [onFinished] asks the screen to
 * leave, [onSignedOut] to go back to the sign-in.
 */
@OptIn(UnstableApi::class)
internal class PlayerController(
    context: Context,
    val account: CurrentAccount,
    private val scope: CoroutineScope,
    private val onFinished: () -> Unit,
    private val onSignedOut: () -> Unit,
) {
    private val appContext = context.applicationContext
    private val api = account.playback
    private val content = PlayerContent(account, HttpTvV1LegacyFeaturesClient(account.origin, account.tokens))
    private val fallback: PlaybackFallback

    val player: JularrMedia3Player
    private val stream: PlayerStream
    private val subtitles: PlayerSubtitles
    var state by mutableStateOf(PlayerState(0))
        private set

    private var plan: TvPlaybackV1Plan? = null
    private var progress: PlayerProgress? = null
    private var assetScope: CoroutineScope? = null
    private var sessionJob: Job? = null
    /** Where the next session start goes on, and whether it runs; null leaves it to the server. */
    private var resume: Pair<Long, Boolean>? = null
    private var convertedOnce = false
    private var foreground = true
    private var released = false
    private val ticker = PlayerTicker(this, scope)
    val hold = PlayerHold { player.player }

    init {
        running?.release()
        running = this
        player = JularrMedia3Player(appContext)
        stream = PlayerStream(player, account, onSignedOut)
        subtitles = PlayerSubtitles(account.playbackExtras, player.player, onSignedOut)
        // The app draws the subtitles itself; Media3 shows no text track, also none inside the file.
        player.player.trackSelectionParameters =
            player.player.trackSelectionParameters.buildUpon().setTrackTypeDisabled(C.TRACK_TYPE_TEXT, true).build()
        // Pulling the headphones pauses.
        (player.player as ExoPlayer).setHandleAudioBecomingNoisy(true)
        @Suppress("DEPRECATION")
        val version = appContext.packageManager.getPackageInfo(appContext.packageName, 0).lastUpdateTime
        fallback = PlaybackFallback(JsonFiles(File(appContext.filesDir, "playback")), version)
        player.player.addListener(PlayerEvents(this))
    }

    /** A second request for the running file changes nothing. */
    fun play(assetId: Long) {
        if (state.assetId == assetId && state.phase !is PlayerPhase.Failed) return
        switchTo(assetId, completed = false)
    }

    private fun switchTo(assetId: Long, completed: Boolean) {
        if (released) return
        assetScope?.cancel()
        close(completed)
        hold.end()
        player.player.stop()
        player.player.clearMediaItems()
        stream.clear()
        subtitles.clear()
        resume = null
        convertedOnce = false
        val next = PlayerState(assetId).also { it.quality = PhoneSettings.startQuality(appContext) }
        state = next
        val child = CoroutineScope(scope.coroutineContext + SupervisorJob(scope.coroutineContext.job))
        assetScope = child
        content.load(child, next, ::onContent)
        start()
    }

    fun next(completed: Boolean = false) {
        state.neighbours.next?.let { switchTo(it.mediaAssetId, completed) }
    }

    fun retry() {
        convertedOnce = false
        start()
    }

    /** Opens a new server session for the running file, ending the old one. */
    fun start() {
        val current = state
        val owner = assetScope ?: return
        sessionJob?.cancel()
        sessionJob = owner.launch {
            if (plan != null) {
                resume = current.positionMs to player.player.playWhenReady
                player.player.pause()
                close(completed = false)
            }
            current.phase = PlayerPhase.Loading()
            try {
                open(current)
            } catch (cancel: CancellationException) {
                throw cancel
            } catch (failure: Exception) {
                failed(current, failure)
            }
        }
    }

    private suspend fun open(current: PlayerState) {
        val sync = current.sync
        val audioSync = sync.request()
        // Back to the file's own sync, or not to be remembered: the server forgets what it kept for this file.
        if (audioSync != null && sync.shown.isNeutral) forgetSync(api, scope, current.assetId)
        ProgressSender.settle()
        val capabilities = withContext(Dispatchers.Default) {
            fallback.load()
            PlaybackFallback.without(DeviceCodecs.read(), fallback.excluded(current.assetId))
        }
        val opened = retryWhileStorageWaking(
            start = {
                api.start(current.assetId, capabilities, current.audioKey?.let(Tracks::streamIndex), audioSync, current.quality)
            },
            onWaiting = { attempt, maximum -> current.phase = PlayerPhase.Loading(attempt to maximum) },
        )
        plan = opened
        sync.started(opened.audioOffsetMs, opened.audioTempo)
        if (audioSync != null && !sync.remember) forgetSync(api, scope, current.assetId)
        current.appliedQuality = opened.quality
        if (current.audioKey == null) current.audioKey = opened.audioStreamIndex?.let { "s$it" }
        current.durationMs = opened.durationMs ?: 0L
        val (position, run) = resume ?: (opened.resumePositionMs to true)
        resume = null
        current.positionMs = position
        progress = PlayerProgress(::place, SystemClock::elapsedRealtime) { place, ended, completed ->
            ProgressSender.send(api, opened.playbackSessionId, place, ended, completed) { if (!released) stream.refreshToken() }
        }.also { it.opened() }
        stream.url = opened.streamUrl
        stream.open(current, position, run && foreground)
        current.phase = PlayerPhase.Running
        applySubtitle()
    }

    private fun failed(current: PlayerState, failure: Exception) {
        current.sync.discard()
        if (failure is AppApiException) {
            if (failure.statusCode == 401) return onSignedOut()
            if (failure.code == "playback_conversion_unavailable") fallback.forget()
        }
        current.phase = PlayerPhase.Failed(playerErrorOf(failure))
    }

    private fun onContent() {
        stream.applyPreferences(state)
        if (state.phase == PlayerPhase.Running) applySubtitle()
        ticker.update()
    }

    /** [chosen] after the viewer picked the track, which tries a failed one again. */
    fun applySubtitle(chosen: Boolean = false) {
        assetScope?.let { subtitles.show(it, state, chosen) }
    }

    fun togglePlayback() {
        if (player.player.isPlaying) return player.player.pause()
        if (player.player.playbackState == Player.STATE_ENDED) player.player.seekTo(0)
        player.player.play()
    }

    fun pause() = player.player.pause()

    fun seekTo(targetMs: Long) {
        if (state.phase != PlayerPhase.Running) return
        val duration = state.durationMs
        val target = if (duration > 0) targetMs.coerceIn(0L, duration) else targetMs.coerceAtLeast(0L)
        state.positionMs = target
        player.player.seekTo(target)
    }

    fun seekBy(deltaMs: Long) = seekTo(player.player.currentPosition + deltaMs)
    fun watchCredits() = ticker.watchCredits()

    /** Leaving the screen for the background pauses; coming back leaves it paused. */
    fun setForeground(value: Boolean) {
        foreground = value
        if (!value) {
            player.player.pause()
            progress?.background()
        }
    }

    fun finish(completed: Boolean = false) {
        close(completed)
        onFinished()
    }

    /** Ends the server session with the place reached. */
    private fun close(completed: Boolean) {
        progress?.close(completed)
        progress = null
        plan = null
    }

    fun release() {
        if (released) return
        close(completed = false)
        released = true
        assetScope?.cancel()
        ticker.stop()
        player.player.stop()
        player.close()
        stream.clear()
        subtitles.clear()
        if (running === this) running = null
    }

    private fun place() = PlayerPlace(
        player.player.currentPosition.coerceAtLeast(0),
        player.player.duration.takeIf { it > 0 } ?: plan?.durationMs,
    )

    fun tickProgress() = progress?.tick()
    fun onPlayingChanged(isPlaying: Boolean) {
        state.playing = isPlaying
        subtitles.wake()
        progress?.playingChanged(isPlaying)
        ticker.update()
    }

    fun onPlaybackState(playbackState: Int) {
        state.buffering = playbackState == Player.STATE_BUFFERING
        if (playbackState == Player.STATE_READY) {
            state.ended = false
            player.player.duration.takeIf { it > 0 }?.let { state.durationMs = it }
        }
        if (playbackState == Player.STATE_ENDED) {
            state.ended = true
            // With a next episode the end card offers it first.
            if (state.neighbours.next == null) return finish(completed = true)
        }
        ticker.update()
    }

    fun onSpeed(speed: Float) {
        state.speed = speed
        subtitles.wake()
    }

    fun onJump(positionMs: Long) {
        subtitles.wake()
        if (plan == null) return
        state.positionMs = positionMs.coerceAtLeast(0)
        ticker.update()
    }

    fun onError(errorCode: Int, mimeType: String?) {
        val current = state
        val step = PlaybackFallback.decide(PlaybackFailure(errorCode, mimeType), alreadyRetried = convertedOnce)
        if (step is FallbackStep.RetryWithout) {
            // The server converts what this phone cannot decode; the new session goes on at the same second.
            fallback.remember(step.codec, current.assetId)
            convertedOnce = true
            start()
        } else {
            resume = current.positionMs to true
            close(completed = false)
            current.phase = PlayerPhase.Failed(if (errorCode in 2000..2999) PlayerError.OFFLINE else PlayerError.OTHER)
        }
    }

    companion object {
        val SPEEDS = listOf(0.5f, 0.75f, 1f, 1.25f, 1.5f, 2f)

        /** Media3 allows one session per process: a new player releases the one before. */
        private var running: PlayerController? = null
    }
}
