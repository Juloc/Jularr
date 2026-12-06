package de.juloc.jularr.tv

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class TvLookFormatTest {
    @Test
    fun aServerAccentBecomesAnOpaqueColour() {
        assertEquals(0xFFC8102EL, TvLookFormat.argbOf("#c8102e"))
        assertEquals(0xFF8040F7L, TvLookFormat.argbOf("#8040F7"))
    }

    @Test
    fun anythingElseKeepsTheBuiltInAccent() {
        assertNull(TvLookFormat.argbOf(null))
        assertNull(TvLookFormat.argbOf(""))
        assertNull(TvLookFormat.argbOf("c8102e"))
        assertNull(TvLookFormat.argbOf("#c8102"))
        assertNull(TvLookFormat.argbOf("#c8102ezz"))
        assertNull(TvLookFormat.argbOf("red"))
    }
}
