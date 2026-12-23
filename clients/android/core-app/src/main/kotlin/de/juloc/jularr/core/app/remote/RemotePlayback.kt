package de.juloc.jularr.core.app.remote

import de.juloc.jularr.core.api.remote.RemoteCommandV1
import de.juloc.jularr.core.api.remote.RemoteStateV1

/** A TV's state and when the phone received it, on a clock that only runs forward. */
data class TimedState(val tvId: String, val state: RemoteStateV1, val receivedAtMs: Long) {
    /** While it plays the position counts on from the receipt, times the speed, and never past the end. */
    fun positionAt(nowMs: Long): Long {
        val ran = if (state.isPlaying) ((nowMs - receivedAtMs).coerceAtLeast(0) * state.speed).toLong() else 0L
        val position = (state.positionMs + ran).coerceAtLeast(0)
        return state.durationMs?.let { position.coerceAtMost(it) } ?: position
    }

    /** What the screen shows right after a command, until the TV reports again. */
    fun after(command: RemoteCommandV1, nowMs: Long): TimedState {
        val here = positionAt(nowMs)
        val next = when (command.type) {
            "play" -> state.copy(isPlaying = true, positionMs = here)
            "pause" -> state.copy(isPlaying = false, positionMs = here)
            "seek" -> state.copy(positionMs = command.positionMs ?: here)
            else -> return this
        }
        return TimedState(tvId, next, nowMs)
    }
}
