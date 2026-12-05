package de.juloc.jularr.tv

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class TvUpdateHintsTest {
    @Test
    fun anAppOlderThanTheServerNeedsIsRequired() {
        assertEquals(TvUpdateHint.Required("0.3.0"), TvUpdateHints.choose("0.2.25", "0.3.0", "0.3.1"))
    }

    @Test
    fun aNewerReleaseIsOffered() {
        assertEquals(TvUpdateHint.Available("0.3.1"), TvUpdateHints.choose("0.3.0", "0.3.0", "0.3.1"))
    }

    @Test
    fun anUpToDateOrDevelopmentAppShowsNothing() {
        assertNull(TvUpdateHints.choose("0.3.1", "0.3.0", "0.3.1"))
        assertNull(TvUpdateHints.choose("0.3.0", null, null))
        assertNull(TvUpdateHints.choose("0.1.0-dev", "0.3.0", "0.3.1"))
    }
}
