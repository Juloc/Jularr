package de.juloc.jularr.tv

import de.juloc.jularr.core.api.playbackextras.TvV1MarkerKinds
import de.juloc.jularr.core.api.playbackextras.TvV1PlaybackMarker
import de.juloc.jularr.core.api.playbackextras.TvV1PlaybackPreferences
import de.juloc.jularr.core.api.playbackextras.TvV1SkipModes
import de.juloc.jularr.core.model.ClientMediaSegment

/** Actual V1 server markers into the player's skip controls. */
internal object TvV1PlayerUiMapping {
    fun skipSegments(
        markers: List<TvV1PlaybackMarker>,
        preferences: TvV1PlaybackPreferences?,
    ): List<ClientMediaSegment> = markers.map { marker ->
        val skipMode = modeFor(marker.mediaMarkerKindTypeId, preferences)
        ClientMediaSegment(
            kind = when (marker.mediaMarkerKindTypeId) {
                TvV1MarkerKinds.INTRO -> "intro"
                TvV1MarkerKinds.CREDITS -> "credits"
                TvV1MarkerKinds.RECAP -> "recap"
                TvV1MarkerKinds.PREVIEW -> "preview"
                else -> error("Unknown server marker kind")
            },
            startMs = marker.startMs,
            endMs = marker.endMs,
            canSkip = skipMode != TvV1SkipModes.OFF,
        )
    }

    fun automaticSkipTarget(
        positionMs: Long,
        markers: List<TvV1PlaybackMarker>,
        preferences: TvV1PlaybackPreferences?,
    ): Long? = markers.firstOrNull {
        modeFor(it.mediaMarkerKindTypeId, preferences) == TvV1SkipModes.AUTOMATIC &&
            it.contains(positionMs)
    }?.endMs

    private fun modeFor(kind: Int, p: TvV1PlaybackPreferences?): Int =
        when (kind) {
            TvV1MarkerKinds.INTRO, TvV1MarkerKinds.RECAP -> p?.introSkipModeTypeId ?: TvV1SkipModes.BUTTON
            TvV1MarkerKinds.CREDITS, TvV1MarkerKinds.PREVIEW -> p?.outroSkipModeTypeId ?: TvV1SkipModes.BUTTON
            else -> TvV1SkipModes.OFF
        }
}
