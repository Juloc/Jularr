package de.juloc.jularr.tv.person

import de.juloc.jularr.core.api.catalog.TvWorkCardV1
import de.juloc.jularr.tv.TvCardMark
import de.juloc.jularr.tv.TvLanguages
import org.junit.Assert.assertEquals
import org.junit.Test

class PersonLogicTest {
    private fun work(id: Long, availableUnits: Int, mediaTypeId: Int = 1, audio: List<String> = emptyList()) = TvWorkCardV1(
        id, mediaTypeId, null, "Title $id", 2020, null, null, 0, false, 0, availableUnits, 1, audio, emptyList(), 0, 0,
    )

    @Test fun titlesWithAFileStandInTheLibraryRowAndTheRestBelow() {
        val rows = personRows(listOf(work(1, 0), work(2, 3, audio = listOf("ger")), work(3, 1), work(2, 3)), TvLanguages("de", "de"))

        assertEquals(listOf("work:2", "work:3"), rows.inLibrary.map { it.key })
        assertEquals(listOf("work:1"), rows.more.map { it.key })
        assertEquals(TvCardMark.Audio("de"), rows.inLibrary.first().mark)
        assertEquals(TvCardMark.Download, rows.more.single().mark)
        assertEquals("Title 1 · 2020", rows.more.single().caption)
    }

    @Test fun onlyFilmsAndSeriesAreShown() {
        val rows = personRows(listOf(work(1, 1, mediaTypeId = 999)), null)

        assertEquals(emptyList<Any>(), rows.inLibrary + rows.more)
    }
}
