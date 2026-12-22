package de.juloc.jularr.tv

import de.juloc.jularr.core.api.tvlegacy.TvV1PlaybackAssetInfo

/** The navigation steps that must carry real server ids: open a work, play an asset, move to its neighbour. */
internal object TvV1AppController {
    fun open(
        current: TvV1NavigationState,
        destination: TvV1CatalogPage,
        workId: Long? = null,
        personId: Long? = null,
        workUnitId: Long? = null,
    ): TvV1NavigationState =
        TvV1Navigation.open(current, destination, workId, personId, workUnitId)

    fun work(current: TvV1NavigationState, workId: Long): TvV1NavigationState {
        require(workId > 0) { "A V1 WorkId must be positive." }
        return open(current, TvV1CatalogPage.Details, workId = workId)
    }

    fun playback(
        current: TvV1NavigationState,
        mediaAssetId: Long,
        workId: Long?,
        workUnitId: Long?,
    ): TvV1NavigationState {
        require(mediaAssetId > 0) { "Playback requires a real MediaAssetId." }
        require(workId == null || workId > 0)
        require(workUnitId == null || workUnitId > 0)
        return open(current, TvV1CatalogPage.Player, workId = workId, workUnitId = workUnitId)
    }

    fun verifiedNeighbour(
        current: TvV1NavigationState,
        requestedAssetId: Long,
        neighbour: TvV1PlaybackAssetInfo,
    ): TvV1NavigationState {
        require(current.page == TvV1CatalogPage.Player) { "Only an active player may switch assets." }
        require(requestedAssetId > 0 && neighbour.mediaAssetId == requestedAssetId) {
            "Playback asset response did not match the requested MediaAssetId."
        }
        require(neighbour.workId > 0)
        // A new playback asset never inherits the previous WorkUnitId. Asset IDs are
        // *not* WorkUnit IDs. Keep the genuine WorkId returned by the asset endpoint.
        return current.copy(
            current = current.current.copy(workId = neighbour.workId, workUnitId = null),
        )
    }

    fun back(current: TvV1NavigationState): TvV1NavigationState = TvV1Navigation.back(current)
}
