package de.juloc.jularr.core.app

import de.juloc.jularr.core.app.server.ServerOrigin
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertThrows
import org.junit.Assert.assertTrue
import org.junit.Test

class ServerOriginTest {
    @Test
    fun normalizesServerOriginWithoutTrailingSlash() {
        assertEquals("https://jularr.example.com", ServerOrigin.normalize(" HTTPS://Jularr.Example.com/ "))
        assertEquals("http://192.0.2.10:8080", ServerOrigin.normalize("http://192.0.2.10:8080"))
    }

    @Test
    fun anAddressTypedWithoutSchemeIsHttps() {
        assertEquals(listOf("https://jularr.example.com"), ServerOrigin.fromInput(" jularr.example.com "))
        assertEquals(listOf("https://jularr.example.com:8443"), ServerOrigin.fromInput("jularr.example.com:8443"))
        assertEquals(listOf("http://192.0.2.10:8080"), ServerOrigin.fromInput("http://192.0.2.10:8080"))
        assertEquals("jularr.example.com", ServerOrigin.display("https://jularr.example.com"))
    }

    @Test
    fun onlyAServerAtHomeIsAlsoTriedWithoutEncryption() {
        assertEquals(listOf("https://media:8080", "http://media:8080"), ServerOrigin.fromInput("media:8080"))
        listOf("10.1.2.3", "172.16.0.1", "media.local", "media.fritz.box").forEach { assertTrue(it, ServerOrigin.isAtHome(it)) }
        listOf("192.0.2.10", "172.32.0.1", "jularr.example.com", "local.example.com").forEach { assertFalse(it, ServerOrigin.isAtHome(it)) }
    }

    @Test
    fun rejectsOtherSchemesCredentialsPathsAndQueries() {
        listOf(
            "", "file:///data/jularr", "https://user:password@example.com", "https://example.com/jularr",
            "https://example.com/?token=secret", "https://example.com/#player",
        ).forEach { input ->
            assertThrows(input, Exception::class.java) { ServerOrigin.fromInput(input) }
        }
    }
}
