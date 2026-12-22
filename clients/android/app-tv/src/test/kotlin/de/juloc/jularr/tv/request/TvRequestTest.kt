package de.juloc.jularr.tv.request

import de.juloc.jularr.core.api.catalog.TvRequestStateV1
import de.juloc.jularr.tv.details.DetailsMainAction
import de.juloc.jularr.tv.details.DetailsPlay
import de.juloc.jularr.tv.details.canCancel
import de.juloc.jularr.tv.details.mainAction
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class TvRequestTest {
    private fun request(kind: TvRequestKind, language: String = "de", found: List<String> = emptyList()) =
        TvRequest(1, kind, language = language, found = found)

    private fun missing(own: TvRequest?, canRequest: Boolean = true, requested: Boolean = false) =
        mainAction(DetailsPlay.Nothing, seemsAvailable = false, canPlay = true, canRequest = canRequest, requested = requested, own = own)

    @Test
    fun theRequestDecidesWhatTheButtonOfAMissingTitleSays() {
        assertEquals(DetailsMainAction.Request, missing(null))
        assertEquals(DetailsMainAction.Requested, missing(request(TvRequestKind.Approval)))
        assertEquals(DetailsMainAction.Searching, missing(request(TvRequestKind.Searching)))
        assertEquals(DetailsMainAction.Downloading, missing(request(TvRequestKind.Downloading)))
        assertEquals(DetailsMainAction.LoadLanguage, missing(request(TvRequestKind.NotFound, found = listOf("en"))))
        assertEquals(DetailsMainAction.Notify, missing(request(TvRequestKind.NotFound)))
        // Finished or rejected without files: as if there were none.
        assertEquals(DetailsMainAction.Request, missing(request(TvRequestKind.Done)))
        assertEquals(DetailsMainAction.Request, missing(request(TvRequestKind.Rejected), requested = true))
        assertEquals(
            DetailsMainAction.Play,
            mainAction(DetailsPlay.Movie(5, false), true, true, true, false, request(TvRequestKind.Searching)),
        )
    }

    @Test
    fun onlyAWaitingRequestCanBeTakenBack() {
        val searching = request(TvRequestKind.Searching)
        assertTrue(canCancel(DetailsMainAction.Searching, searching))
        assertFalse(canCancel(DetailsMainAction.Notify, request(TvRequestKind.NotFound)))
        assertFalse(canCancel(DetailsMainAction.Searching, null))
    }

    @Test
    fun onlySearchingAndDownloadingAreAskedAboutAgain() {
        assertEquals(
            listOf(TvRequestKind.Searching, TvRequestKind.Downloading),
            TvRequestKind.entries.filter { request(it).inProgress },
        )
    }

    @Test
    fun otherLanguagesAreOfferedWithoutTheSearchedOneAndAtMostTwo() {
        assertEquals(listOf("en", "ja"), request(TvRequestKind.NotFound, "de", listOf("deu", "eng", "ja", "ja", "fr")).offered)
        assertEquals(emptyList<String>(), request(TvRequestKind.Searching, found = listOf("en")).offered)
    }

    @Test
    fun theServerAnswerIsReadAndAnUnknownStateIsNone() {
        val answer = TvRequestStateV1(3, 7, 3, 142, "de", emptyList(), false)
        assertEquals(TvRequest(3, TvRequestKind.Downloading, 100, "de"), answer.toRequest())
        assertNull(answer.copy(requestStateTypeId = 99).toRequest())
    }
}
