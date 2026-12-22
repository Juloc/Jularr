package de.juloc.jularr.core.app

import de.juloc.jularr.core.app.details.DetailsEpisode
import de.juloc.jularr.core.app.details.DetailsKind
import de.juloc.jularr.core.app.details.DetailsResume
import de.juloc.jularr.core.app.details.DetailsSeason
import de.juloc.jularr.core.app.details.MainAction
import de.juloc.jularr.core.app.details.PlayChoice
import de.juloc.jularr.core.app.details.canCancel
import de.juloc.jularr.core.app.details.detailsMark
import de.juloc.jularr.core.app.details.episodeToPlay
import de.juloc.jularr.core.app.details.mainAction
import de.juloc.jularr.core.app.details.playChoice
import de.juloc.jularr.core.app.details.shownSeason
import de.juloc.jularr.core.app.media.CardMark
import de.juloc.jularr.core.app.request.Request
import de.juloc.jularr.core.app.request.RequestKind
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test
import java.math.BigDecimal

class DetailsLogicTest {
    private fun episode(season: Int, number: Int, asset: Long?, completed: Boolean = false) = DetailsEpisode(
        id = season * 100L + number, season = season, number = BigDecimal(number), title = null, imageUrl = null,
        runtimeMinutes = null, mediaAssetId = asset, progress = null, minutesLeft = null, completed = completed,
    )

    private val seasons = listOf(
        DetailsSeason(0, listOf(episode(0, 1, 50))),
        DetailsSeason(1, listOf(episode(1, 1, 11, completed = true), episode(1, 2, 12))),
        DetailsSeason(2, listOf(episode(2, 1, null))),
    )

    @Test
    fun theNextEpisodeIsTheResumedOneElseTheFirstUnwatched() {
        assertEquals(11L, episodeToPlay(seasons, 11)?.mediaAssetId)
        assertEquals(12L, episodeToPlay(seasons, null)?.mediaAssetId)
        assertEquals(PlayChoice.Nothing, playChoice(DetailsKind.SERIES, listOf(seasons[2]), null, null, null))
        val choice = playChoice(DetailsKind.SERIES, seasons, null, DetailsResume(12, "1", "2", 3), null) as PlayChoice.Episode
        assertEquals(true, choice.resuming)
    }

    @Test
    fun theShownSeasonIsThePickedElseTheNextOneElseTheFirstRegular() {
        assertEquals(2, shownSeason(seasons, 2, seasons[1].episodes[0]))
        assertEquals(0, shownSeason(seasons, null, seasons[0].episodes[0]))
        assertEquals(1, shownSeason(seasons, 9, null))
        assertNull(shownSeason(emptyList(), null, null))
        assertEquals(true, seasons[2].missing)
    }

    @Test
    fun theMainButtonForEveryState() {
        fun own(kind: RequestKind, found: List<String> = emptyList()) = Request(1, kind, language = "de", found = found)
        fun action(play: PlayChoice? = PlayChoice.Nothing, own: Request? = null, canRequest: Boolean = true, requested: Boolean = false) =
            mainAction(play, seemsAvailable = false, canPlay = true, canRequest = canRequest, requested = requested, own = own)

        assertEquals(MainAction.Play, action(PlayChoice.Movie(1, false)))
        assertEquals(MainAction.Resume, action(PlayChoice.Movie(1, true)))
        assertEquals(MainAction.Request, action())
        assertEquals(MainAction.None, action(canRequest = false))
        assertEquals(MainAction.Requested, action(requested = true))
        assertEquals(MainAction.Requested, action(own = own(RequestKind.Approval)))
        assertEquals(MainAction.Searching, action(own = own(RequestKind.Searching)))
        assertEquals(MainAction.Downloading, action(own = own(RequestKind.Downloading)))
        assertEquals(MainAction.LoadLanguage, action(own = own(RequestKind.NotFound, listOf("eng"))))
        assertEquals(MainAction.Notify, action(own = own(RequestKind.NotFound)))
        assertEquals(MainAction.Request, action(own = own(RequestKind.Rejected)))
        assertEquals(MainAction.Play, mainAction(null, true, canPlay = true, canRequest = true, requested = false))
        assertEquals(MainAction.None, mainAction(PlayChoice.Movie(1, false), true, canPlay = false, canRequest = true, requested = false))
        assertEquals(true, canCancel(MainAction.Downloading, own(RequestKind.Downloading)))
        assertEquals(false, canCancel(MainAction.Notify, own(RequestKind.NotFound)))
    }

    @Test
    fun theMarkFollowsTheRequest() {
        fun mark(own: Request?) = detailsMark(false, own, null, null, null)
        assertEquals(CardMark.Download, mark(null))
        assertEquals(CardMark.None, mark(Request(1, RequestKind.Searching)))
        assertEquals(CardMark.Missing("de"), mark(Request(1, RequestKind.NotFound, language = "ger")))
    }
}
