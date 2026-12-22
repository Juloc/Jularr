package de.juloc.jularr.core.app

import de.juloc.jularr.core.app.server.ServerOrigin
import org.junit.Assert.assertEquals
import org.junit.Assert.assertThrows
import org.junit.Test

class ServerOriginTest {
    @Test
    fun normalizesServerOriginWithoutTrailingSlash() {
        assertEquals("https://jularr.example.com", ServerOrigin.normalize(" HTTPS://Jularr.Example.com/ "))
        assertEquals("http://192.0.2.10:8080", ServerOrigin.normalize("http://192.0.2.10:8080"))
    }

    @Test
    fun anAddressTypedWithoutSchemeIsHttps() {
        assertEquals("https://jularr.example.com", ServerOrigin.fromInput(" jularr.example.com "))
        assertEquals("https://jularr.example.com:8443", ServerOrigin.fromInput("jularr.example.com:8443"))
        assertEquals("http://192.0.2.10:8080", ServerOrigin.fromInput("http://192.0.2.10:8080"))
        assertEquals("jularr.example.com", ServerOrigin.display("https://jularr.example.com"))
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
