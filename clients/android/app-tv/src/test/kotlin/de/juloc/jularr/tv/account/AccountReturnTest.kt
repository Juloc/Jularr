package de.juloc.jularr.tv.account

import de.juloc.jularr.tv.TvFocusMemory
import de.juloc.jularr.tv.TvV1CatalogPage
import de.juloc.jularr.tv.TvV1NavigationEntry
import de.juloc.jularr.tv.TvV1NavigationState
import org.junit.Assert.assertNull
import org.junit.Assert.assertSame
import org.junit.Test

class AccountReturnTest {
    private val settings = AccountReturn.Place(TvV1NavigationState(TvV1NavigationEntry(TvV1CatalogPage.Settings)), TvFocusMemory())

    @Test fun theSameAccountComesBackToItsPageOnce() {
        val places = AccountReturn()
        places.keep("a", settings)
        assertSame(settings, places.take("a"))
        assertNull(places.take("a"))
    }

    @Test fun anotherAccountNeverSeesThePageAndClearsIt() {
        val places = AccountReturn()
        places.keep("a", settings)
        assertNull(places.take("b"))
        assertNull(places.take("a"))
    }

    @Test fun withoutAnAccountNothingIsKept() {
        val places = AccountReturn()
        places.keep(null, settings)
        assertNull(places.take(null))
    }
}
