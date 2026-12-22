package de.juloc.jularr.phone.player

import de.juloc.jularr.core.app.player.ProgressRules

/** The place in the video at one moment. */
internal data class PlayerPlace(val positionMs: Long, val durationMs: Long?)

/**
 * Sends the place of one server session when [ProgressRules] say so. [send] takes the place, whether the session ends and
 * whether the video was seen to its end.
 */
internal class PlayerProgress(
    private val place: () -> PlayerPlace,
    private val now: () -> Long,
    private val send: (PlayerPlace, ended: Boolean, completed: Boolean) -> Unit,
) {
    private val rules = ProgressRules()

    fun opened() = rules.opened(now())

    fun tick() {
        if (rules.tick(now())) send(place(), false, false)
    }

    fun playingChanged(isPlaying: Boolean) {
        if (rules.playingChanged(isPlaying, now())) send(place(), false, false)
    }

    fun background() {
        if (rules.background()) send(place(), false, false)
    }

    /** Ends the session, on leaving or when another stream replaces it. */
    fun close(completed: Boolean) {
        if (rules.close()) send(place(), true, completed)
    }
}
