package de.juloc.jularr.core.player.subtitles

import android.os.Handler
import androidx.media3.common.C
import androidx.media3.common.Player

/** One shown subtitle track. */
fun interface SubtitleSource {
    /** Shows what is due at [videoMs] and names the next video time at which that changes; null when never again. */
    fun show(videoMs: Long): Long?
}

/** A wait is never longer, so that a drifting player clock is caught up with soon. */
private const val LONGEST_WAIT_MS = 1_000L

/** How long to sleep until [nextVideoMs]; null when nothing moves or nothing is left to come. */
internal fun wakeDelayMs(videoMs: Long, nextVideoMs: Long?, speed: Float, isPlaying: Boolean): Long? {
    if (!isPlaying || nextVideoMs == null || speed <= 0f) return null
    return ((nextVideoMs - videoMs) / speed).toLong().coerceIn(1L, LONGEST_WAIT_MS)
}

/**
 * Keeps the sources in step with the player: it reads the position when something happens to the player and otherwise
 * sleeps until the next change, so a film with subtitles costs nothing between two lines. Main thread only.
 */
class SubtitleClock(private val player: Player) {
    private val handler = Handler(player.applicationLooper)
    private var sources: List<SubtitleSource> = emptyList()
    private val tick = Runnable { tick() }
    private val listener = object : Player.Listener {
        override fun onEvents(player: Player, events: Player.Events) = refresh()
    }

    init {
        // The player draws no text of its own: everything on screen comes from the sources.
        player.trackSelectionParameters = player.trackSelectionParameters.buildUpon()
            .setTrackTypeDisabled(C.TRACK_TYPE_TEXT, true)
            .build()
        player.addListener(listener)
    }

    fun show(sources: List<SubtitleSource>) {
        this.sources = sources
        refresh()
    }

    fun refresh() {
        handler.removeCallbacks(tick)
        handler.post(tick)
    }

    fun release() {
        sources = emptyList()
        player.removeListener(listener)
        handler.removeCallbacks(tick)
    }

    private fun tick() {
        val position = player.currentPosition.coerceAtLeast(0L)
        var next: Long? = null
        for (source in sources) {
            val change = source.show(position) ?: continue
            next = next?.let { minOf(it, change) } ?: change
        }
        wakeDelayMs(position, next, player.playbackParameters.speed, player.isPlaying)?.let { handler.postDelayed(tick, it) }
    }
}
