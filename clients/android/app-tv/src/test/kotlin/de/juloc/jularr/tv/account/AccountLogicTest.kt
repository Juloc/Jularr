package de.juloc.jularr.tv.account

import de.juloc.jularr.tv.TvV1SavedAccount
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class AccountLogicTest {
    @Test fun thePickerOffersOnlyAccountsThatCanSignIn() {
        val accounts = listOf(TvV1SavedAccount("a", "Alex", true), TvV1SavedAccount("b", "", false))
        assertEquals(listOf("a"), pickerAccounts(accounts).map { it.id })
    }

    @Test fun anUnreadNameIsNoName() {
        assertEquals("Mia", accountName(TvV1SavedAccount("a", " Mia ", true)))
        assertNull(accountName(TvV1SavedAccount("a", "", true)))
        assertNull(accountName(TvV1SavedAccount("a", "Anmeldung 2", true)))
    }

    @Test fun removingAnAccountPicksOneThatCanSignIn() {
        val slots = listOf("a" to true, "b" to false, "c" to true)
        assertEquals("c", nextActiveAccount(slots, removed = "a", active = "a"))
        assertEquals("c", nextActiveAccount(slots, removed = "b", active = "c"))
        assertNull(nextActiveAccount(listOf("a" to true), removed = "a", active = "a"))
    }

    @Test fun theCodeStandsInTwoGroups() {
        assertEquals("123·456", groupedCode("123456"))
        assertEquals("ABCD", groupedCode("ABCD"))
    }
}
