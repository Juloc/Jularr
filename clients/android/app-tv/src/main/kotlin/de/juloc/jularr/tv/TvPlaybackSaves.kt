package de.juloc.jularr.tv

import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.joinAll
import kotlinx.coroutines.launch
import kotlinx.coroutines.withTimeoutOrNull

/** The player's position saves outlive the player, so leaving never waits; whoever reads a position waits for them. */
internal object TvPlaybackSaves {
    private const val LIMIT_MS = 5_000L
    // Made on the first save, so tests without a main dispatcher can read positions.
    private val scope by lazy { CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate) }
    private val running = mutableMapOf<Long, Job>()

    fun save(mediaAssetId: Long, send: suspend () -> Unit) {
        running[mediaAssetId] = scope.launch { withTimeoutOrNull(LIMIT_MS) { send() } }
    }

    /** Waits, at most a few seconds, for the save of one video, or of all of them. */
    suspend fun await(mediaAssetId: Long? = null) {
        val waiting = running.filterKeys { mediaAssetId == null || it == mediaAssetId }.values.filter { it.isActive }
        if (waiting.isNotEmpty()) withTimeoutOrNull(LIMIT_MS) { waiting.joinAll() }
    }
}
