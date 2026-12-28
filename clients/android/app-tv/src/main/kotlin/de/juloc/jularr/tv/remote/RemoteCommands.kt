package de.juloc.jularr.tv.remote

import android.view.KeyEvent
import de.juloc.jularr.core.api.playback.TvRemoteCommandV1

/** What a command of a phone asks of the TV. */
internal sealed interface RemoteAction {
    data class Press(val keyCode: Int) : RemoteAction
    data object Back : RemoteAction

    /** The app's own start page, never the system's. */
    data object Home : RemoteAction

    /** Goes to the player itself, not through keys. */
    sealed interface Player : RemoteAction
    data object Play : Player
    data object Pause : Player
    data class SeekTo(val positionMs: Long) : Player
    data object Previous : Player
    data object Next : Player
    data class Audio(val key: String) : Player
    /** A null key turns subtitles off. */
    data class Subtitle(val key: String?) : Player

    /** Replaces the whole text of the focused field. */
    class Type(val text: String) : RemoteAction
    data object SubmitText : RemoteAction
}

/** Null for a command this app does not know, or one without the value it needs: it is skipped. */
internal fun remoteAction(command: TvRemoteCommandV1): RemoteAction? = when (command.type) {
    "key" -> when (command.key) {
        "up" -> RemoteAction.Press(KeyEvent.KEYCODE_DPAD_UP)
        "down" -> RemoteAction.Press(KeyEvent.KEYCODE_DPAD_DOWN)
        "left" -> RemoteAction.Press(KeyEvent.KEYCODE_DPAD_LEFT)
        "right" -> RemoteAction.Press(KeyEvent.KEYCODE_DPAD_RIGHT)
        "ok" -> RemoteAction.Press(KeyEvent.KEYCODE_DPAD_CENTER)
        "playPause" -> RemoteAction.Press(KeyEvent.KEYCODE_MEDIA_PLAY_PAUSE)
        "back" -> RemoteAction.Back
        "home" -> RemoteAction.Home
        else -> null
    }
    "play" -> RemoteAction.Play
    "pause" -> RemoteAction.Pause
    "seek" -> command.positionMs?.takeIf { it >= 0 }?.let(RemoteAction::SeekTo)
    "previous" -> RemoteAction.Previous
    "next" -> RemoteAction.Next
    "audio" -> command.trackKey?.let(RemoteAction::Audio)
    "subtitle" -> RemoteAction.Subtitle(command.trackKey)
    "text" -> command.text?.let(RemoteAction::Type)
    "submitText" -> RemoteAction.SubmitText
    else -> null
}
