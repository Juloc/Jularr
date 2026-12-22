package de.juloc.jularr.core.app

import de.juloc.jularr.core.app.media.EpisodeTitle
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class EpisodeTitleTest {
    private val four = "4.0".toBigDecimal()

    @Test
    fun aTitleThatOnlyCountsIsNoTitle() {
        listOf("Folge 4", "Episode 4", "episode 04", "Ep. 4", "4", "#4", "第4話", " Folge 4 ").forEach {
            assertNull(it, EpisodeTitle.own(it, four))
        }
        assertNull(EpisodeTitle.own("", four))
        assertNull(EpisodeTitle.own(null, four))
    }

    @Test
    fun aRealTitleStays() {
        assertEquals("Der Abschied", EpisodeTitle.own("Der Abschied", four))
        assertEquals("Folge 5", EpisodeTitle.own("Folge 5", four))
        assertEquals("4 Freunde", EpisodeTitle.own("4 Freunde", four))
        assertEquals("Folge 4", EpisodeTitle.own("Folge 4", null))
    }
}
