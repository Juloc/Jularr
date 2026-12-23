package de.juloc.jularr.phone.ui

import org.junit.Assert.assertEquals
import org.junit.Test

class StatusBarTest {
    @Test
    fun aPageIsScrolledOnceItsStartHasMoved() {
        assertEquals(false, isScrolled(0, 0, 10))
        assertEquals(false, isScrolled(0, 10, 10))
        assertEquals(true, isScrolled(0, 11, 10))
        assertEquals(true, isScrolled(1, 0, 10))
    }

    @Test
    fun iconsAreWhiteInTheDarkLookAndOverAPicture() {
        assertEquals(true, lightStatusIcons(lightLook = false, pictureUnder = false))
        assertEquals(true, lightStatusIcons(lightLook = true, pictureUnder = true))
        assertEquals(false, lightStatusIcons(lightLook = true, pictureUnder = false))
    }
}
