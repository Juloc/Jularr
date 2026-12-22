package de.juloc.jularr.core.app

import de.juloc.jularr.core.app.media.resolveArtworkSource
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class ArtworkSourceTest {
    private val server = "https://jularr.example.com:8443"

    @Test
    fun relativeArtworkUsesServerOriginAndAuthentication() {
        val source = resolveArtworkSource(server, "/artwork/1/poster?v=1")!!
        assertEquals("$server/artwork/1/poster?v=1", source.url)
        assertTrue(source.authenticated)
    }

    @Test
    fun otherHostsAndPortsNeverReceiveJularrAuthentication() {
        assertFalse(resolveArtworkSource(server, "https://cdn.example.org/poster.jpg")!!.authenticated)
        assertFalse(resolveArtworkSource(server, "https://jularr.example.com/poster.jpg")!!.authenticated)
    }

    @Test
    fun blankArtworkIsIgnored() {
        assertNull(resolveArtworkSource(server, "   "))
    }
}
