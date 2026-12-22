package de.juloc.jularr.tv.remote

import android.view.KeyEvent
import de.juloc.jularr.core.api.playback.TvRemoteCommandV1
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class RemoteCommandsTest {
    private fun command(type: String, key: String? = null, positionMs: Long? = null, trackKey: String? = null) =
        TvRemoteCommandV1("id", type, key, positionMs, trackKey)

    private class Tv : RemoteTv {
        val done = mutableListOf<String>()
        override fun steered() = Unit
        override fun press(keyCode: Int) { done += "press $keyCode" }
        override fun back() { done += "back" }
        override fun home() { done += "home" }
    }

    @Test fun eachKeyIsTheRemotesKey() {
        val codes = mapOf(
            "up" to KeyEvent.KEYCODE_DPAD_UP,
            "down" to KeyEvent.KEYCODE_DPAD_DOWN,
            "left" to KeyEvent.KEYCODE_DPAD_LEFT,
            "right" to KeyEvent.KEYCODE_DPAD_RIGHT,
            "ok" to KeyEvent.KEYCODE_DPAD_CENTER,
            "playPause" to KeyEvent.KEYCODE_MEDIA_PLAY_PAUSE,
        )
        codes.forEach { (key, code) -> assertEquals(RemoteAction.Press(code), remoteAction(command("key", key))) }
        assertEquals(RemoteAction.Back, remoteAction(command("key", "back")))
        assertEquals(RemoteAction.Home, remoteAction(command("key", "home")))
    }

    @Test fun playerCommandsCarryTheirValue() {
        assertEquals(RemoteAction.SeekTo(9_000), remoteAction(command("seek", positionMs = 9_000)))
        assertEquals(RemoteAction.Audio("s2"), remoteAction(command("audio", trackKey = "s2")))
        assertEquals(RemoteAction.Subtitle(null), remoteAction(command("subtitle")))
    }

    @Test fun unknownOrIncompleteCommandsAreSkippedAndTheRestKeepsItsOrder() {
        listOf(command("dance"), command("key", "volume"), command("seek"), command("audio"), command("text"))
            .forEach { assertNull(remoteAction(it)) }
        val tv = Tv()
        val steer = RemoteSteer(tv)
        listOf(command("key", "up"), command("dance"), command("key", "back"), command("key", "home")).forEach(steer::run)
        assertEquals(listOf("press ${KeyEvent.KEYCODE_DPAD_UP}", "back", "home"), tv.done)
    }
}
