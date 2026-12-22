package de.juloc.jularr.tv.grid

import org.junit.Assert.assertEquals
import org.junit.Test

class GridLogicTest {
    private val keys = listOf("a", "b", "c")

    @Test fun theRemoteReturnsToTheCardItLeft() {
        assertEquals(2, GridLogic.focusIndex(keys, "c"))
    }

    @Test fun aCardThatIsGoneHandsItsPlaceToTheOneThatMovedIn() {
        assertEquals(1, GridLogic.focusIndex(keys, "gone", was = 1))
        assertEquals(2, GridLogic.focusIndex(keys, null, was = 7))
    }

    @Test fun withoutAMemoryItIsTheFirstAndAnEmptyListHasNone() {
        assertEquals(0, GridLogic.focusIndex(keys, null))
        assertEquals(-1, GridLogic.focusIndex(emptyList(), "a"))
    }
}
