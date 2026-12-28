package de.juloc.jularr.tv.remote

import de.juloc.jularr.core.api.playback.TvRemoteCommandV1

/** The TV's own remote, as far as a phone uses it. */
internal interface RemoteTv {
    /** A phone is at work: like a press on the real remote, it keeps the screen saver away. */
    fun steered()
    fun press(keyCode: Int)
    fun back()
    fun home()
}

/** Carries each command out where it belongs. */
internal class RemoteSteer(private val tv: RemoteTv, private val board: RemoteBoard) {
    fun run(command: TvRemoteCommandV1) {
        val action = remoteAction(command) ?: return
        tv.steered()
        when (action) {
            is RemoteAction.Press -> tv.press(action.keyCode)
            RemoteAction.Back -> tv.back()
            RemoteAction.Home -> {
                board.player?.leave()
                tv.home()
            }
            is RemoteAction.Player -> board.player?.run(action)
            is RemoteAction.Type -> board.textField?.type(action.text)
            RemoteAction.SubmitText -> board.textField?.submit()
        }
    }
}
