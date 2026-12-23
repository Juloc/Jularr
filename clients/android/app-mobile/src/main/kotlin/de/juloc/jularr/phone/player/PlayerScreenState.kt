package de.juloc.jularr.phone.player

import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue

internal enum class PlayerPanel {
    SETTINGS, QUALITY, SPEED, AUDIO, SUBTITLES, STYLE, SHIFT, SYNC, TWO_POINT, JUMP_BACK, JUMP_FORWARD, CHAPTERS
}

/** A brightness or volume swipe that is running; [level] is 0 to 1, null "automatic". */
internal data class LevelSwipe(val volume: Boolean, val level: Float?)

/** A double tap that just skipped: the side and how far in this run. */
internal data class SkipFlash(val side: Int, val totalMs: Long)

/** What is open on the player's screen; it has nothing to do with the video itself. */
internal class PlayerScreenState {
    var controls by mutableStateOf(true)
    var panel by mutableStateOf<PlayerPanel?>(null)
    var locked by mutableStateOf(false)
    /** Counts the taps on a locked screen; each shows the unlock button again. */
    var lockTaps by mutableIntStateOf(0)
    /** Counts the uses of the controls, so they do not fade while used. */
    var touches by mutableIntStateOf(0)
    var scrubMs by mutableStateOf<Long?>(null)
    var level by mutableStateOf<LevelSwipe?>(null)
    var skip by mutableStateOf<SkipFlash?>(null)
    /** The account has a TV, and the list to choose one is open. */
    var hasTv by mutableStateOf(false)
    var tvSheet by mutableStateOf(false)

    fun touched() {
        touches++
    }

    fun open(next: PlayerPanel?) {
        panel = next
        controls = true
        touched()
    }

    fun reset() {
        controls = true
        panel = null
        scrubMs = null
        level = null
        skip = null
        tvSheet = false
        touched()
    }
}
