package de.juloc.jularr.tv.remote

import android.view.KeyEvent
import de.juloc.jularr.core.api.playback.TvRemoteCommandV1
import de.juloc.jularr.core.api.playback.TvRemoteStateV1
import de.juloc.jularr.tv.player.PlayerEffect
import de.juloc.jularr.tv.player.RowAction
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

    @Test fun playerCommandsGoToThePlayerAndHomeLeavesItFirst() {
        val tv = Tv()
        val board = RemoteBoard()
        val port = object : RemotePlayerPort {
            override fun run(action: RemoteAction.Player) { tv.done += action.toString() }
            override fun leave() { tv.done += "leave" }
        }
        board.showPlayer(port, TvRemoteStateV1())
        val steer = RemoteSteer(tv, board)
        listOf(command("pause"), command("audio", trackKey = "s1"), command("key", "home")).forEach(steer::run)
        assertEquals(listOf("Pause", "Audio(key=s1)", "leave", "home"), tv.done)
    }

    @Test fun thePlayerTakesTheStepsOfItsPanels() {
        assertEquals(PlayerEffect.Activate(RowAction.Audio("s2")), playerEffect(RemoteAction.Audio("s2"), emptyList()))
        assertEquals(PlayerEffect.Activate(RowAction.Subtitle(null)), playerEffect(RemoteAction.Subtitle(null), emptyList()))
        assertEquals(PlayerEffect.Activate(RowAction.Subtitle("f1")), playerEffect(RemoteAction.Subtitle("f1"), listOf("f1")))
        assertNull(playerEffect(RemoteAction.Subtitle("gone"), listOf("f1")))
        assertEquals(PlayerEffect.SeekTo(5), playerEffect(RemoteAction.SeekTo(5), emptyList()))
    }

    @Test fun typingReachesOnlyAFieldThatHasOffered() {
        val tv = Tv()
        val board = RemoteBoard()
        val steer = RemoteSteer(tv, board)
        val field = object : RemoteTextPort {
            override fun type(text: String) { tv.done += "type $text" }
            override fun submit() { tv.done += "submit" }
        }
        val type = TvRemoteCommandV1("id", "text", text = "dune")

        steer.run(type)
        assertNull(board.state.value.textInput)
        board.showText(field, "du")
        assertEquals("du", board.state.value.textInput)
        steer.run(type)
        steer.run(command("submitText"))
        board.leaveText(field)
        steer.run(type)

        assertEquals(listOf("type dune", "submit"), tv.done)
        assertNull(board.state.value.textInput)
    }

    @Test fun unknownOrIncompleteCommandsAreSkippedAndTheRestKeepsItsOrder() {
        listOf(command("dance"), command("key", "volume"), command("seek"), command("audio"), command("text"))
            .forEach { assertNull(remoteAction(it)) }
        val tv = Tv()
        val steer = RemoteSteer(tv, RemoteBoard())
        listOf(command("key", "up"), command("dance"), command("key", "back"), command("key", "home")).forEach(steer::run)
        assertEquals(listOf("press ${KeyEvent.KEYCODE_DPAD_UP}", "back", "home"), tv.done)
    }
}
