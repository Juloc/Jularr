package de.juloc.jularr.phone.player

import android.os.SystemClock
import androidx.media3.common.Player
import de.juloc.jularr.core.api.AppApiException
import de.juloc.jularr.core.api.playbackextras.TvV1PlaybackExtrasClient
import de.juloc.jularr.core.app.player.SubtitleParts
import de.juloc.jularr.core.app.player.WebVtt
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeoutOrNull
import kotlin.math.abs

/** What has been loaded of one track, and how the loading went. */
private class LoadedTrack {
    val parts = SubtitleParts()
    var failures = 0
    /** Set after the last try; only choosing the track again tries once more. */
    var gaveUp = false
    var reported = false
    var askedMs = 0L
    var askedAt = 0L
}

/**
 * Shows the chosen subtitle: reads it from the server, part by part, and puts the cue of the player's position into the state.
 * It sleeps until the next cue changes; while the video is paused or without subtitles it does nothing.
 */
internal class PlayerSubtitles(
    private val extras: TvV1PlaybackExtrasClient,
    private val player: Player,
    private val onSignedOut: () -> Unit,
) {
    private val tracks = HashMap<String, LoadedTrack>()
    private val wakes = Channel<Unit>(Channel.CONFLATED)
    private var job: Job? = null
    private var shown: Pair<PlayerState, String>? = null

    /** Something changed that decides what is shown: the position, running or not, the speed or the shift. */
    fun wake() {
        wakes.trySend(Unit)
    }

    /** Follows the state's chosen track; [again] after the viewer chose it, which also forgets earlier failures. */
    fun show(scope: CoroutineScope, state: PlayerState, again: Boolean) {
        val key = state.subtitleKey?.takeIf { wanted -> state.tracks.any { it.key == wanted } }
        if (key != null && !again && job?.isActive == true && shown == state to key) return wake()
        stop()
        state.cue = ""
        state.subtitleLoading = false
        if (key == null) return
        val track = tracks.getOrPut("${state.assetId}/$key", ::LoadedTrack)
        if (again) {
            track.failures = 0
            track.gaveUp = false
            track.reported = false
        }
        shown = state to key
        job = scope.launch { follow(state, key, track) }
    }

    fun clear() {
        stop()
        tracks.clear()
    }

    private fun stop() {
        job?.cancel()
        shown = null
    }

    private suspend fun follow(state: PlayerState, key: String, track: LoadedTrack) = coroutineScope {
        var loading: Job? = null
        while (true) {
            val shift = state.subtitleShiftMs
            val position = player.currentPosition.coerceAtLeast(0)
            val at = (position - shift).coerceAtLeast(0)
            val playing = player.isPlaying
            state.cue = track.parts.cues.textAt(position, shift)

            val covered = track.parts.covers(at)
            // A jump away from what is on its way: that answer would not help.
            if (loading?.isActive == true && !covered && abs(at - track.askedMs) > NEAR_MS) {
                loading?.cancel()
                loading = null
            }
            var askIn: Long? = null
            // Not before the stream stands at its place: while it opens, the position still says 0.
            if (loading?.isActive != true && !track.gaveUp && state.phase == PlayerPhase.Running) {
                val due = track.parts.dueInMs(at)
                if (due == 0L && (playing || !covered)) {
                    val ask = track.parts.askAt(at)
                    // The same place is not asked for again and again when the answer did not reach further.
                    val pause = if (abs(ask - track.askedMs) <= NEAR_MS) track.askedAt + RETRY_MS - SystemClock.elapsedRealtime() else 0
                    if (pause > 0 && track.askedAt > 0) {
                        askIn = pause
                    } else {
                        track.askedMs = ask
                        track.askedAt = SystemClock.elapsedRealtime()
                        // Woken once the job is over, so the next turn sees it as done.
                        loading = launch { load(state, key, track, ask) }.apply { invokeOnCompletion { wake() } }
                    }
                } else if (due != null && due > 0 && playing) {
                    askIn = wallMs(due)
                }
            }
            state.subtitleLoading = !track.parts.isStarted && loading?.isActive == true

            val change = if (playing) track.parts.cues.nextChange(position, shift)?.let { wallMs(it - position) } else null
            val wait = listOfNotNull(change, askIn).minOrNull()
            if (wait == null) wakes.receive() else withTimeoutOrNull(wait.coerceAtLeast(5)) { wakes.receive() }
        }
    }

    /** Playing time as time on the clock, rounded up so the change has happened. */
    private fun wallMs(playingMs: Long): Long = (playingMs / player.playbackParameters.speed).toLong() + 1

    private suspend fun load(state: PlayerState, key: String, track: LoadedTrack, askMs: Long) {
        while (true) {
            try {
                val part = extras.subtitlePart(state.assetId, key, askMs)
                val cues = withContext(Dispatchers.Default) { WebVtt.parse(part.value) }
                track.parts.add(askMs, part.untilMs, cues)
                track.failures = 0
                break
            } catch (cancel: CancellationException) {
                throw cancel
            } catch (failure: Exception) {
                if ((failure as? AppApiException)?.statusCode == 401) {
                    track.gaveUp = true
                    onSignedOut()
                    break
                }
                if (!track.reported) {
                    track.reported = true
                    state.subtitleFailed = true
                }
                if (++track.failures > TRIES_AGAIN) {
                    track.gaveUp = true
                    break
                }
                delay(RETRY_MS)
                track.askedAt = SystemClock.elapsedRealtime()
            }
        }
    }

    private companion object {
        const val RETRY_MS = 10_000L
        const val TRIES_AGAIN = 3
        /** Closer than this to the asked place, the answer on its way still serves. */
        const val NEAR_MS = 30_000L
    }
}
