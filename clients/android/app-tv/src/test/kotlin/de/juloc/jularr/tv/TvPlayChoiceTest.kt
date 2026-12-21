package de.juloc.jularr.tv

import de.juloc.jularr.core.api.catalog.TvWorkAvailabilityV1
import de.juloc.jularr.core.model.AnimeDetail
import de.juloc.jularr.core.model.EpisodeSummary
import de.juloc.jularr.core.model.Season
import org.junit.Assert.assertEquals
import org.junit.Test

class TvPlayChoiceTest {
    private fun episode(id: String, number: Int, hasMedia: Boolean) = EpisodeSummary(id, 1, number, "E$number", hasMedia, false)

    private fun work(episodes: List<EpisodeSummary>, assets: Map<String, Long?>, movies: List<TvWorkAvailabilityV1> = emptyList(), more: Boolean = false) =
        TvV1ClientFlow.Work(
            title = "T", isWatchlisted = false,
            detail = AnimeDetail("1", "T", "T", null, null, null, null, 2026, "TV", listOf(Season(1, episodes))),
            episodeByUnit = emptyMap(), fractionalEpisodes = emptyList(), assetByUnit = assets,
            availableMovieAssets = movies, hasMoreMovieAssets = more,
        )

    private fun asset(id: Long) = TvWorkAvailabilityV1(
        id = id, workVersionId = 1, workEditionId = 1, workUnitId = null, mediaAssetTypeId = 1, workUnitTypeId = null,
        unitNumber = null, parentUnitNumber = null, fileCount = 1, sizeBytes = 1, durationMs = null, isAvailable = true,
        height = null, audioLanguages = emptyList(), subtitleLanguages = emptyList(), resumePositionMs = null,
        isCompleted = false, isEmulated = false, groupName = null, unitTitle = null, hasProgress = false,
        platformName = null, unitImageUrl = null, discNumber = null,
    )

    @Test
    fun aSeriesPlaysItsFirstEpisodeWithAFile() {
        val choice = tvPlayChoice(work(listOf(episode("a", 1, false), episode("b", 2, true), episode("c", 3, true)), mapOf("b" to 22L)))
        assertEquals(TvPlayChoice.Episode("b", 22L), choice)
    }

    @Test
    fun aFilmWithOneFilePlaysItAndWithSeveralLetsTheViewerPick() {
        assertEquals(TvPlayChoice.Movie(5), tvMovieChoice(listOf(asset(5)), hasMore = false))
        assertEquals(TvPlayChoice.Editions, tvMovieChoice(listOf(asset(5), asset(6)), hasMore = false))
        assertEquals(TvPlayChoice.Editions, tvMovieChoice(listOf(asset(5)), hasMore = true))
    }

    @Test
    fun withoutAFileThereIsNothingToPlay() {
        assertEquals(TvPlayChoice.None, tvPlayChoice(work(listOf(episode("a", 1, false)), emptyMap())))
    }
}
