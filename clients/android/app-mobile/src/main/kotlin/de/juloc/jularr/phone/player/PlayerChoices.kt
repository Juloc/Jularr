package de.juloc.jularr.phone.player

import androidx.media3.common.PlaybackParameters
import de.juloc.jularr.core.api.playback.TvPlaybackV1Client
import de.juloc.jularr.core.app.player.SubtitleShift
import de.juloc.jularr.core.app.player.Tracks
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import java.math.BigDecimal
import java.math.RoundingMode

/** What the panels change: sound, subtitles, speed, quality and the audio sync. */
internal class PlayerChoices(private val controller: PlayerController, private val scope: CoroutineScope) {
    private var syncStart: Job? = null

    private val state: PlayerState get() = controller.state

    /** The server chooses the sound stream when it opens a new session. */
    fun audio(key: String) {
        if (key == state.audioKey || Tracks.streamIndex(key) == null) return
        state.audioKey = key
        state.tracks.firstOrNull { it.key == key }?.language?.takeIf { it.isNotBlank() }?.let { language ->
            val player = controller.player.player
            player.trackSelectionParameters = player.trackSelectionParameters.buildUpon().setPreferredAudioLanguage(language).build()
        }
        controller.start()
    }

    /** A null key turns subtitles off. */
    fun subtitle(key: String?) {
        state.subtitleKey = key
        state.subtitleShiftMs = 0
        controller.applySubtitle(chosen = true)
    }

    fun shiftSubtitle(direction: Int) {
        state.subtitleShiftMs = SubtitleShift.step(state.subtitleShiftMs, direction)
        controller.applySubtitle()
    }

    fun speed(value: Float) {
        controller.player.player.playbackParameters = PlaybackParameters(value)
        val exact = BigDecimal.valueOf(value.toDouble()).setScale(2, RoundingMode.HALF_UP)
        scope.launch {
            try {
                controller.account.playbackExtras.saveSpeed(exact)
            } catch (cancel: CancellationException) {
                throw cancel
            } catch (_: Exception) {
                // The speed stays for this visit.
            }
        }
    }

    fun quality(id: Int) {
        if (state.quality == id) return
        state.quality = id
        controller.start()
    }

    fun shiftSound(direction: Int) = changeSync { shiftBy(direction) }

    fun tempo(direction: Int) = changeSync { tempoBy(direction) }

    fun markSync() = state.sync.mark(controller.player.player.currentPosition.coerceAtLeast(0))

    fun applySync() = changeSync { match(controller.player.player.currentPosition.coerceAtLeast(0)) }

    fun restartSync() = state.sync.restartPoints()

    fun resetSync() = changeSync { reset() }

    fun rememberSync(on: Boolean) {
        val sync = state.sync
        sync.remember = on
        if (sync.shown.isNeutral) return
        if (on) {
            // A new session with the same values is what makes the server keep them.
            sync.choose(sync.shown)
            controller.start()
        } else {
            forgetSync(controller.account.playback, scope, state.assetId)
        }
    }

    /** Repeated taps change the value many times; the session is replaced once it rests. */
    private fun changeSync(change: PlayerSync.() -> Unit) {
        val target = state
        target.sync.change()
        syncStart?.cancel()
        syncStart = scope.launch {
            delay(900)
            if (controller.state === target && target.sync.chosen != target.sync.sent) controller.start()
        }
    }
}

/** A server without remembered sync has nothing to forget. */
internal fun forgetSync(client: TvPlaybackV1Client, scope: CoroutineScope, assetId: Long) {
    scope.launch {
        try {
            client.resetAudioSync(assetId)
        } catch (cancel: CancellationException) {
            throw cancel
        } catch (_: Exception) {
            // Nothing to forget.
        }
    }
}
