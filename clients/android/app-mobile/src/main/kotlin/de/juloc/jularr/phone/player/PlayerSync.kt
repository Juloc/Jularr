package de.juloc.jularr.phone.player

import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import de.juloc.jularr.core.api.playback.TvPlaybackV1AudioSync
import de.juloc.jularr.core.app.player.AudioSync
import de.juloc.jularr.core.app.player.AudioSyncMath
import de.juloc.jularr.core.app.player.SyncPoint
import de.juloc.jularr.core.app.player.TwoPointResult

/** "Adjust audio" of one video: what the viewer chose, and what the running session applies. */
internal class PlayerSync {
    /** What the running session applies, as the server reports it (also what it remembered for this file). */
    private var applied by mutableStateOf(AudioSync())

    /** The viewer's choice of this visit; null leaves it to what the server remembered. */
    var chosen by mutableStateOf<AudioSync?>(null)
        private set

    /** The choice the last session start carried. */
    var sent: AudioSync? = null
        private set
    var remember by mutableStateOf(true)
    var firstPoint by mutableStateOf<SyncPoint?>(null)
        private set
    var problem by mutableStateOf<TwoPointResult?>(null)
        private set

    val shown: AudioSync get() = chosen ?: applied

    fun request(): TvPlaybackV1AudioSync? {
        sent = chosen
        return chosen?.let { TvPlaybackV1AudioSync(it.offsetMs, it.tempo) }
    }

    fun started(offsetMs: Int, tempo: Double) {
        applied = AudioSync(offsetMs, tempo)
    }

    /** The server could not play with this choice; the next try goes without it. */
    fun discard() {
        chosen = null
        sent = null
    }

    fun choose(sync: AudioSync) {
        chosen = sync
    }

    fun shiftBy(direction: Int) = choose(shown.copy(offsetMs = AudioSyncMath.stepOffset(shown.offsetMs, direction)))

    fun tempoBy(direction: Int) = choose(shown.copy(tempo = AudioSyncMath.stepTempo(shown.tempo, direction)))

    fun mark(positionMs: Long) {
        firstPoint = SyncPoint(positionMs, shown)
        problem = null
    }

    fun match(positionMs: Long) {
        val first = firstPoint ?: return
        when (val result = AudioSyncMath.twoPoint(first, SyncPoint(positionMs, shown))) {
            is TwoPointResult.Matched -> {
                choose(result.sync)
                restartPoints()
            }
            else -> problem = result
        }
    }

    fun restartPoints() {
        firstPoint = null
        problem = null
    }

    fun reset() {
        choose(AudioSync())
        restartPoints()
    }
}
