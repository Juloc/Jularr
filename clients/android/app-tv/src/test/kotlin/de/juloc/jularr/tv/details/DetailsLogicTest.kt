package de.juloc.jularr.tv.details

import de.juloc.jularr.tv.TvCardMark
import de.juloc.jularr.tv.TvLanguages
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class DetailsLogicTest {
    private val german = TvLanguages("de", "de")

    @Test
    fun theEpisodeInContinueWatchingPlaysFirst() {
        val seasons = listOf(season(1, episode(1, completed = true), episode(2)), season(2, episode(3), episode(4, progress = 0.4f)))
        assertEquals(4L, episodeToPlay(seasons, resumeAssetId = 1004)?.id)
    }

    @Test
    fun withoutContinueTheFirstUnwatchedEpisodeThereIsPlays() {
        val seasons = listOf(
            season(1, episode(1, completed = true), episode(2, completed = true)),
            season(2, episode(3, asset = null), episode(4), episode(5)),
        )
        assertEquals(4L, episodeToPlay(seasons, null)?.id)
    }

    @Test
    fun aContinueEntryOfAnEpisodeWithoutFileIsIgnored() {
        val seasons = listOf(season(1, episode(1, completed = true), episode(2)))
        assertEquals(2L, episodeToPlay(seasons, resumeAssetId = 9999)?.id)
    }

    @Test
    fun whenEverythingIsWatchedTheFirstEpisodeThereIsPlays() {
        val seasons = listOf(season(1, episode(1, asset = null), episode(2, completed = true), episode(3, completed = true)))
        assertEquals(2L, episodeToPlay(seasons, null)?.id)
    }

    @Test
    fun specialsComeLastAndNothingThereMeansNoEpisode() {
        val seasons = listOf(season(0, episode(9)), season(2, episode(3)), season(1, episode(1, asset = null)))
        assertEquals(3L, episodeToPlay(seasons, null)?.id)
        assertNull(episodeToPlay(listOf(season(1, episode(1, asset = null))), null))
        assertNull(episodeToPlay(emptyList(), null))
    }

    @Test
    fun aFilmPlaysTheFileInTheWantedLanguageThenTheSharpestOne() {
        val files = listOf(edition(1, 2160, listOf("eng")), edition(2, 720, listOf("ger")), edition(3, 1080, listOf("deu"), size = 9))
        assertEquals(3L, bestEdition(files, german)?.assetId)
        assertEquals(1L, bestEdition(files, null)?.assetId)
        assertNull(bestEdition(emptyList(), german))
    }

    @Test
    fun playTargetKnowsResumingAndWaitsForTheFiles() {
        val resume = DetailsResume(1002, "1", "2", 15)
        val seasons = listOf(season(1, episode(1), episode(2)))
        val series = playTarget(DetailsKind.SERIES, seasons, null, resume, german) as DetailsPlay.Episode
        assertEquals(2L, series.episode.id)
        assertTrue(series.resuming)
        assertNull(playTarget(DetailsKind.SERIES, null, null, resume, german))
        val notResumed = playTarget(DetailsKind.SERIES, seasons, null, null, german) as DetailsPlay.Episode
        assertEquals(1L, notResumed.episode.id)
        assertEquals(false, notResumed.resuming)

        assertEquals(DetailsPlay.Movie(5, true), playTarget(DetailsKind.MOVIE, null, listOf(edition(5), edition(6)), DetailsResume(5, null, null, 3), german))
        assertEquals(DetailsPlay.Movie(6, false), playTarget(DetailsKind.MOVIE, null, listOf(edition(5), edition(6, 1080)), null, german))
        assertEquals(DetailsPlay.Nothing, playTarget(DetailsKind.MOVIE, null, emptyList(), null, german))
        assertNull(playTarget(DetailsKind.MOVIE, null, null, null, german))
    }

    @Test
    fun theMainButtonPlaysResumesRequestsOrSaysRequested() {
        val episode = DetailsPlay.Episode(episode(1), resuming = false)
        assertEquals(DetailsMainAction.Play, mainAction(episode, true, canPlay = true, canRequest = false, requested = false))
        assertEquals(DetailsMainAction.Resume, mainAction(DetailsPlay.Movie(1, true), true, true, false, false))
        assertEquals(DetailsMainAction.Request, mainAction(DetailsPlay.Nothing, false, true, canRequest = true, requested = false))
        assertEquals(DetailsMainAction.Requested, mainAction(DetailsPlay.Nothing, false, true, true, requested = true))
        assertEquals(DetailsMainAction.None, mainAction(DetailsPlay.Nothing, false, true, canRequest = false, requested = false))
    }

    @Test
    fun beforeTheFilesAreKnownTheWorkRecordDecidesAndNoPlaybackRightMeansNoPlay() {
        assertEquals(DetailsMainAction.Play, mainAction(null, seemsAvailable = true, canPlay = true, canRequest = true, requested = false))
        assertEquals(DetailsMainAction.Request, mainAction(null, seemsAvailable = false, canPlay = true, canRequest = true, requested = false))
        assertEquals(DetailsMainAction.None, mainAction(null, true, canPlay = false, canRequest = false, requested = false))
        assertEquals(DetailsMainAction.None, mainAction(DetailsPlay.Movie(1, false), true, canPlay = false, canRequest = false, requested = false))
    }

    @Test
    fun theRequestLanguageIsThePickThenTheViewersAudioThenTheFirst() {
        val locales = listOf(DetailsLocale(1, "en-US", "English"), DetailsLocale(2, "de-DE", "Deutsch"), DetailsLocale(3, "fr-FR", "Francais"))
        assertEquals(3L, requestLocale(locales, 3, german)?.id)
        assertEquals(2L, requestLocale(locales, null, german)?.id)
        assertEquals(1L, requestLocale(locales, null, TvLanguages("ja", "ja"))?.id)
        assertEquals(1L, requestLocale(locales, 99, null)?.id)
        assertNull(requestLocale(emptyList(), null, german))
    }

    @Test
    fun theSeasonShownIsThePickThenTheNextEpisodesThenTheFirstRegularOne() {
        val seasons = listOf(season(0, episode(9)), season(1, episode(1)), season(2, episode(3)))
        assertEquals(2, shownSeason(seasons, 2, null))
        assertEquals(2, shownSeason(seasons, null, episode(3, season = 2)))
        assertEquals(1, shownSeason(seasons, null, null))
        assertEquals(1, shownSeason(seasons, 7, null))
        assertEquals(0, shownSeason(listOf(season(0, episode(9))), null, null))
        assertNull(shownSeason(emptyList(), null, null))
    }

    @Test
    fun theMarkIsDownloadWhenMissingAndTheLanguageOfTheFilesWhenThere() {
        assertEquals(TvCardMark.Download, detailsMark(false, null, german))
        assertEquals(TvCardMark.None, detailsMark(true, null, german))
        assertEquals(TvCardMark.Audio("de"), detailsMark(true, listOf(edition(1, audio = listOf("ger"))), german))
        assertEquals(TvCardMark.None, detailsMark(true, listOf(edition(1, audio = listOf("jpn"))), german))
    }

    @Test
    fun longTitlesGetSmallerType() {
        assertEquals(39, titleSizeSp("Die Odyssee"))
        assertEquals(32, titleSizeSp("x".repeat(50)))
        assertEquals(26, titleSizeSp("x".repeat(80)))
    }
}
