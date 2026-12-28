package de.juloc.jularr.core.app.player

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class QualityByNetworkTest {
    @Test
    fun theNetworkDecidesWhichDefaultCounts() {
        assertEquals(2, QualityByNetwork.pick(metered = false, wifi = 2, mobile = 4))
        assertEquals(4, QualityByNetwork.pick(metered = true, wifi = 2, mobile = 4))
    }

    @Test
    fun withoutAChoiceTheServerDecides() {
        assertNull(QualityByNetwork.pick(metered = true, wifi = 3, mobile = null))
        assertNull(QualityByNetwork.pick(metered = false, wifi = null, mobile = 4))
    }
}
