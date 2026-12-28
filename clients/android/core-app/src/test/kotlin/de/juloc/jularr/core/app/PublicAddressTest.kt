package de.juloc.jularr.core.app

import de.juloc.jularr.core.app.server.PublicAddress
import java.io.IOException
import kotlinx.coroutines.runBlocking
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class PublicAddressTest {
    private val home = "http://10.0.0.5:8097"
    private val domain = "https://jularr.example.com"

    private fun find(found: String, vararg servers: Pair<String, String?>): String? = runBlocking {
        val known = servers.toMap()
        PublicAddress.of(found) { if (it in known) known[it] else throw IOException("No answer") }
    }

    @Test
    fun aServerFoundAtHomeIsKeptUnderItsPublicAddress() {
        assertEquals(domain, find(home, home to "$domain/", domain to "$domain/"))
    }

    @Test
    fun theLocalAddressStaysWithoutAUsablePublicOne() {
        assertNull("none is set", find(home, home to null))
        assertNull("it does not answer from here", find(home, home to domain))
        assertNull("another server answers there", find(home, home to domain, domain to "https://other.example.com"))
        assertNull("nothing answers", find(home))
        assertNull("not only an address", find(home, home to "$domain/jularr", "$domain/jularr" to "$domain/jularr"))
    }

    @Test
    fun aTokenNeverLeavesTheHouseUnprotected() {
        val plain = "http://jularr.example.com"
        assertNull(find(home, home to plain, plain to plain))
        assertEquals("http://media.local", find(home, home to "http://media.local", "http://media.local" to "http://media.local"))
    }

    @Test
    fun anAddressFromOutsideIsNotAsked() {
        assertNull(find(domain, domain to "https://other.example.com", "https://other.example.com" to "https://other.example.com"))
    }
}
