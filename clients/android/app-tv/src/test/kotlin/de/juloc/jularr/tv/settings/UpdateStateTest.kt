package de.juloc.jularr.tv.settings

import de.juloc.jularr.core.update.GitHubRelease
import de.juloc.jularr.core.update.GitHubReleaseAsset
import de.juloc.jularr.core.update.UpdateCheckResult
import org.junit.Assert.assertEquals
import org.junit.Test
import java.io.File

class UpdateStateTest {
    private val info = UpdateCheckResult.UpdateAvailable(
        GitHubRelease("tv-v0.9.4", null, "https://example.com", false, false, "## Changes\n- Player fixes", emptyList()),
        "0.9.4",
        GitHubReleaseAsset("tv.apk", "https://example.com/tv.apk", 18L * 1024 * 1024),
        null,
    )

    private fun TvUpdateState.run(vararg events: TvUpdateEvent) = events.fold(this) { state, event -> state.on(event) }

    @Test fun aFoundUpdateLoadsAndGetsReadyToInstall() {
        val file = File("tv.apk")
        val loading = TvUpdateState.Idle.run(TvUpdateEvent.Check, TvUpdateEvent.Checked(info), TvUpdateEvent.Download, TvUpdateEvent.Progress(5, 10))
        assertEquals(TvUpdateState.Downloading(info, 5, 10), loading)
        assertEquals(TvUpdateState.ReadyToInstall(info, file), loading.on(TvUpdateEvent.Downloaded(file)))
    }

    @Test fun cancelGoesBackToTheOfferAndLaterPutsItAway() {
        val offered = TvUpdateState.Idle.run(TvUpdateEvent.Check, TvUpdateEvent.Checked(info))
        val cancelled = offered.run(TvUpdateEvent.Download, TvUpdateEvent.Cancel)
        assertEquals(offered, cancelled)
        // A late answer of the cancelled download changes nothing.
        assertEquals(offered, cancelled.run(TvUpdateEvent.Progress(1, 2), TvUpdateEvent.Downloaded(File("tv.apk"))))
        assertEquals(TvUpdateState.Idle, offered.on(TvUpdateEvent.Later))
    }

    @Test fun checkResultsAndFailures() {
        val checking = TvUpdateState.Idle.on(TvUpdateEvent.Check)
        assertEquals(TvUpdateState.UpToDate, checking.on(TvUpdateEvent.Checked(UpdateCheckResult.UpToDate)))
        assertEquals(TvUpdateState.Failed("no net"), checking.on(TvUpdateEvent.Checked(UpdateCheckResult.Error("no net"))))
        assertEquals(TvUpdateState.Idle, TvUpdateState.Idle.on(TvUpdateEvent.Download))
        val loading = TvUpdateState.Downloading(info, 0, 10)
        assertEquals(loading, loading.on(TvUpdateEvent.Check))
    }

    @Test fun sizesProgressAndTheFirstNoteLine() {
        assertEquals(18L, megabytes(info.apkAsset.sizeBytes))
        assertEquals(0f, downloadShare(5, -1), 0f)
        assertEquals(0.5f, downloadShare(5, 10), 0f)
        assertEquals("Player fixes", releaseNote(info.release.body))
    }
}
