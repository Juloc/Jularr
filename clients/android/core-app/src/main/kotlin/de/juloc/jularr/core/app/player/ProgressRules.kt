package de.juloc.jularr.core.app.player

/** When the place in the video is sent to the server: every 10 s while playing, on pause, in the background and on leaving. */
class ProgressRules(private val intervalMs: Long = 10_000L) {
    private var started = false
    private var lastSavedAt = 0L
    private var playing = false

    /** A session is open; nothing is sent before. */
    fun opened(nowMs: Long) {
        started = true
        playing = false
        lastSavedAt = nowMs
    }

    fun tick(nowMs: Long): Boolean {
        if (!started || !playing || nowMs - lastSavedAt < intervalMs) return false
        lastSavedAt = nowMs
        return true
    }

    /** True when a running video was just paused. */
    fun playingChanged(isPlaying: Boolean, nowMs: Long): Boolean {
        val paused = started && playing && !isPlaying
        playing = isPlaying
        if (paused) lastSavedAt = nowMs
        return paused
    }

    fun background(): Boolean = started

    /** The last save of a session, once. */
    fun close(): Boolean {
        val send = started
        started = false
        return send
    }
}
