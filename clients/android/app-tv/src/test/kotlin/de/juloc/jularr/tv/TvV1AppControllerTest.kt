package de.juloc.jularr.tv

import de.juloc.jularr.core.api.tvlegacy.TvV1PlaybackAssetInfo
import org.junit.Assert.assertEquals
import org.junit.Assert.assertThrows
import org.junit.Test
import java.math.BigDecimal

class TvV1AppControllerTest {
    @Test fun openingAWorkRequiresAPositiveId() {
        val work = TvV1AppController.work(TvV1NavigationState(), 81)
        assertEquals(81L, work.current.workId)
        assertThrows(IllegalArgumentException::class.java) {
            TvV1AppController.work(work, -1)
        }
    }

    @Test fun playbackDoesNotConfuseTheRealAssetWithWorkOrUnitId() {
        val work = TvV1AppController.work(TvV1NavigationState(), 31)
        val playing = TvV1AppController.playback(work, 9009, 31, 410)
        assertEquals(31L, playing.current.workId)
        assertEquals(410L, playing.current.workUnitId)
        assertEquals(TvV1CatalogPage.Player, playing.page)
        assertEquals(31L, TvV1AppController.back(playing).current.workId)
        assertThrows(IllegalArgumentException::class.java) {
            TvV1AppController.playback(work, 0, 31, 410)
        }
    }

    @Test fun verifiedNextAssetDoesNotInventAnEpisodeId() {
        val playing = TvV1AppController.playback(TvV1NavigationState(), 9002, 31, 410)
        val next = TvV1PlaybackAssetInfo(
            mediaAssetId = 9003,
            workId = 31,
            canonicalTitle = "Series",
            mediaAssetTypeId = 1,
            workUnitTypeId = 2,
            unitNumber = BigDecimal("4.5"),
            parentUnitNumber = BigDecimal.ONE,
            unitTitle = "Special",
            resumePositionMs = 1200,
            previousMediaAssetId = 9002,
            nextMediaAssetId = null,
        )
        val moved = TvV1AppController.verifiedNeighbour(playing, 9003, next)
        assertEquals(31L, moved.current.workId)
        assertEquals(null, moved.current.workUnitId)
        assertThrows(IllegalArgumentException::class.java) {
            TvV1AppController.verifiedNeighbour(playing, 9004, next)
        }
    }
}
