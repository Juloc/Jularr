package de.juloc.jularr.core.app

import de.juloc.jularr.core.api.AppApiClient
import de.juloc.jularr.core.api.AppApiException
import de.juloc.jularr.core.api.DeviceTokenStore
import de.juloc.jularr.core.app.session.AccountSlots
import de.juloc.jularr.core.app.session.DeviceSession
import de.juloc.jularr.core.app.session.PairingFlow
import de.juloc.jularr.core.app.session.SecretText
import de.juloc.jularr.core.app.session.groupedCode
import de.juloc.jularr.core.app.session.nextActiveAccount
import de.juloc.jularr.core.model.DevicePairingClaim
import de.juloc.jularr.core.model.DevicePairingRequest
import de.juloc.jularr.core.model.DevicePairingStarted
import de.juloc.jularr.core.model.DevicePlatform
import de.juloc.jularr.core.model.InstanceCapabilities
import kotlinx.coroutines.runBlocking
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertThrows
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.IOException

private const val SERVER = "https://jularr.example.com"

private class MemoryText : SecretText {
    var text: String? = null
    override fun read() = text
    override fun write(text: String) {
        this.text = text
    }
}

/** Claims answer in order: false is not confirmed yet, true pairs, an exception is thrown. */
private class FakeApi(private val tokens: DeviceTokenStore, private val claims: ArrayDeque<Any>) : AppApiClient {
    var started = 0
    val replaced = mutableListOf<String?>()

    override suspend fun startPairing(request: DevicePairingRequest): DevicePairingStarted {
        replaced += request.replacesPairingId
        started++
        return DevicePairingStarted("pair$started", "12345$started", "2026-10-22T10:00:00Z")
    }

    override suspend fun claimPairing(pairingId: String): DevicePairingClaim {
        val next = claims.removeFirst()
        if (next is Exception) throw next
        val paired = next as Boolean
        if (paired) tokens.update("token")
        return DevicePairingClaim(paired)
    }

    override suspend fun capabilities() = InstanceCapabilities(listOf("profile.playback"), listOf("Library"))
}

class SessionTest {
    private val claims = ArrayDeque<Any>()
    private val secret = MemoryText()
    private var api: FakeApi? = null

    private fun session() = DeviceSession(AccountSlots(secret), "Phone", DevicePlatform.Android) { _, tokens ->
        FakeApi(tokens, claims).also { api = it }
    }.apply { selectServer(SERVER) }

    private fun failure(status: Int) = AppApiException(status, "code", "key", null, "message")

    @Test
    fun twoAccountsNeverShareCredentialsEvenWhenAnOldCallRotatesLate() {
        val session = session()
        val first = session.accountKey!!
        claims.add(true)
        runBlocking { session.claimPairing("pair") }
        val oldStore = session.authenticatedTokenStore()
        session.beginNewAccount()

        oldStore.update("rotated-late")

        assertNotEquals(first, session.accountKey)
        assertFalse(session.hasDeviceToken)
        session.selectAccount(first)
        assertEquals("rotated-late", session.authenticatedTokenStore().current)
    }

    @Test
    fun removingAnAccountForgetsItsTokenEvenForALateAnswer() {
        val session = session()
        val only = session.accountKey!!
        claims.add(true)
        runBlocking { session.claimPairing("pair") }
        val oldStore = session.authenticatedTokenStore()

        session.removeAccount(only)
        oldStore.update("late")

        assertNotEquals(only, session.accountKey)
        assertFalse(session.hasDeviceToken)
        assertFalse(secret.text!!.contains("late"))
    }

    @Test
    fun leavingAPairingReturnsToTheOtherAccountAndKeepsNoEmptySlot() {
        val session = session()
        assertFalse(session.leavePairing())
        claims.add(true)
        runBlocking { session.claimPairing("pair") }
        session.nameAccount(session.accountKey!!, "Mia")
        session.beginNewAccount()

        assertTrue(session.leavePairing())

        assertEquals("Mia", session.accounts().single().label)
        assertTrue(session.hasDeviceToken)
    }

    @Test
    fun aRevokedTokenIsForgottenAndReported() {
        val session = session()
        var lost: String? = null
        session.onTokenLost = { lost = it }
        claims.add(true)
        runBlocking { session.claimPairing("pair") }

        session.authenticatedTokenStore().clear()

        assertEquals(session.accountKey, lost)
        assertTrue(session.accounts().none { it.hasToken })
        assertNull(AccountSlots(secret).loadToken(SERVER, session.accountKey!!))
    }

    @Test
    fun pairingWaitsOutErrorsAndReplacesAnExpiredCode() {
        val session = session()
        claims.addAll(listOf(false, IOException("offline"), failure(503), failure(404), true))
        val codes = mutableListOf<String>()
        var pauses = 0

        val rights = runBlocking { PairingFlow(session) { pauses++ }.run(null) { codes += it.code } }

        assertEquals(listOf("123451", "123452"), codes)
        assertEquals(listOf(null, "pair1"), api!!.replaced)
        assertEquals(5, pauses)
        assertEquals(listOf("Library"), rights.modules)
    }

    @Test
    fun aResumedPairingKeepsItsCodeAndAnotherErrorEndsIt() {
        val session = session()
        claims.add(failure(400))
        val resumed = DevicePairingStarted("old", "000111", "2026-10-22T10:00:00Z")
        val codes = mutableListOf<String>()

        assertThrows(AppApiException::class.java) {
            runBlocking { PairingFlow(session) {}.run(resumed) { codes += it.code } }
        }
        assertEquals(listOf("000111"), codes)
        assertEquals(0, api!!.started)
    }

    private fun AccountSlots.pair(server: String, token: String): String {
        val id = createAccount(server)
        storeToken(server, id, token)
        return id
    }

    /** A server with one account only, so the first slot is used. */
    private fun AccountSlots.first(server: String, token: String): String =
        ensureAccount(server).also { storeToken(server, it, token) }

    @Test
    fun theSameUserPairedAgainKeepsOneSlotInTheOlderPlaceWithTheNewToken() {
        val slots = AccountSlots(secret)
        val old = slots.first(SERVER, "old")
        slots.renameAccount(SERVER, old, "Mia")
        slots.identifyAccount(SERVER, old, 7)
        val other = slots.pair(SERVER, "other")
        val again = slots.pair(SERVER, "new")

        assertEquals(listOf(old), slots.identifyAccount(SERVER, again, 7))

        assertEquals(listOf(again, other), slots.listAccounts(SERVER).map { it.id })
        assertEquals("Mia", slots.listAccounts(SERVER).first().label)
        assertEquals("new", slots.loadToken(SERVER, again))
        assertEquals(again, slots.ensureAccount(SERVER))
        assertFalse(secret.text!!.contains("\"old\""))
    }

    @Test
    fun anotherUserKeepsBothSlots() {
        val slots = AccountSlots(secret)
        val first = slots.first(SERVER, "a")
        slots.identifyAccount(SERVER, first, 7)
        val second = slots.pair(SERVER, "b")

        assertEquals(emptyList<String>(), slots.identifyAccount(SERVER, second, 8))
        assertEquals(listOf(first, second), slots.listAccounts(SERVER).map { it.id })
    }

    @Test
    fun theSameUserNumberOnAnotherServerIsSomeoneElse() {
        val elsewhere = "https://other.example.com"
        val slots = AccountSlots(secret)
        val here = slots.first(SERVER, "a")
        slots.identifyAccount(SERVER, here, 7)
        val there = slots.first(elsewhere, "b")

        assertEquals(emptyList<String>(), slots.identifyAccount(elsewhere, there, 7))
        assertEquals("a", slots.loadToken(SERVER, here))
    }

    @Test
    fun aSlotWithoutUserIdIsUnknownUntilItIsLoaded() {
        val slots = AccountSlots(secret)
        val old = slots.first(SERVER, "a")
        slots.renameAccount(SERVER, old, "Mia")
        val again = slots.pair(SERVER, "b")
        slots.renameAccount(SERVER, again, "Mia")

        // The same name says nothing.
        assertEquals(emptyList<String>(), slots.identifyAccount(SERVER, again, 7))
        assertEquals(2, slots.listAccounts(SERVER).size)

        assertEquals(listOf(again), slots.identifyAccount(SERVER, old, 7))
        assertEquals(listOf(old), slots.listAccounts(SERVER).map { it.id })
        assertEquals("a", slots.loadToken(SERVER, old))
    }

    @Test
    fun theNextActiveAccountPrefersOneThatCanSignIn() {
        assertEquals("c", nextActiveAccount(listOf("a" to true, "b" to false, "c" to true), "a", "a"))
        assertEquals("b", nextActiveAccount(listOf("a" to true, "b" to false), "a", "b"))
        assertNull(nextActiveAccount(listOf("a" to true), "a", "a"))
        assertEquals("516 788", groupedCode("516788"))
    }
}
