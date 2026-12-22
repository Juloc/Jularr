package de.juloc.jularr.core.app.player

import de.juloc.jularr.core.api.tvlegacy.TvV1PlaybackAssetInfo
import kotlinx.coroutines.CancellationException

/** The running file and the real files before and after it, as the server names them. */
data class Neighbours(
    val current: TvV1PlaybackAssetInfo?,
    val previous: TvV1PlaybackAssetInfo? = null,
    val next: TvV1PlaybackAssetInfo? = null,
)

/** A neighbour that cannot be read is left out; episode numbers are never guessed. */
suspend fun loadNeighbours(mediaAssetId: Long, read: suspend (Long) -> TvV1PlaybackAssetInfo): Neighbours {
    suspend fun find(id: Long?): TvV1PlaybackAssetInfo? = try {
        id?.let { wanted -> read(wanted).takeIf { it.mediaAssetId == wanted } }
    } catch (cancel: CancellationException) {
        throw cancel
    } catch (_: Exception) {
        null
    }
    val current = find(mediaAssetId) ?: return Neighbours(null)
    return Neighbours(current, find(current.previousMediaAssetId), find(current.nextMediaAssetId))
}
