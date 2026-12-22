package de.juloc.jularr.tv.settings

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class ConfirmationTest {
    @Test fun signOutAndEndingASessionHappenOnlyAfterTheConfirmingPressAndOnlyOnce() {
        val asked = Confirmation<String>().ask("session")
        assertEquals("session", asked.pending)
        val (after, target) = asked.confirm()
        assertEquals("session", target)
        assertNull(after.pending)
        assertNull(after.confirm().second)
    }

    @Test fun givingUpDoesNothing() {
        assertNull(Confirmation<String>().ask("session").cancel().confirm().second)
    }
}
