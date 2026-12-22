package de.juloc.jularr.phone.player

import org.junit.Assert.assertEquals
import org.junit.Test

class PlayerProgressTest {
    private var now = 0L
    private var position = 0L
    private val sent = mutableListOf<String>()
    private val progress = PlayerProgress({ PlayerPlace(position, 100_000) }, { now }) { place, ended, completed ->
        sent += "${place.positionMs} $ended $completed"
    }

    private fun at(time: Long) {
        now = time
        position = time
        progress.tick()
    }

    @Test
    fun nothingIsSentBeforeASessionIsOpen() {
        progress.playingChanged(true)
        at(30_000)
        progress.background()
        progress.close(completed = false)
        assertEquals(emptyList<String>(), sent)
    }

    @Test
    fun everyTenSecondsWhilePlaying() {
        progress.opened()
        progress.playingChanged(true)
        at(9_000)
        at(10_000)
        at(15_000)
        at(20_500)
        assertEquals(listOf("10000 false false", "20500 false false"), sent)
    }

    @Test
    fun onPauseInTheBackgroundAndOnceOnLeaving() {
        progress.opened()
        progress.playingChanged(true)
        position = 3_000
        progress.playingChanged(false)
        at(60_000)
        progress.background()
        progress.close(completed = true)
        progress.close(completed = false)
        assertEquals(listOf("3000 false false", "60000 false false", "60000 true true"), sent)
    }
}
