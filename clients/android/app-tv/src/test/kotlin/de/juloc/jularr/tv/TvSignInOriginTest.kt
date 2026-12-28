package de.juloc.jularr.tv

import kotlinx.coroutines.runBlocking
import org.junit.Assert.assertEquals
import org.junit.Test

class TvSignInOriginTest {
    // Built from numbers, so that no home network address is written into the repository.
    private val home = "http://" + listOf(192, 168, 1, 2).joinToString(".") + ":8080"
    private val public = "https://jularr.example.com"

    @Test
    fun aNewHomeServerIsKeptUnderItsPublicAddress() = runBlocking {
        assertEquals(public, signInOrigin(home, signedIn = false) { public })
        assertEquals(home, signInOrigin(home, signedIn = false) { null })
    }

    @Test
    fun aServerAlreadySignedInKeepsItsAddress() = runBlocking {
        assertEquals(home, signInOrigin(home, signedIn = true) { public })
    }
}
