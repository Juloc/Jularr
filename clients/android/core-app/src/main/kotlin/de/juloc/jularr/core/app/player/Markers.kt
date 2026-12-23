package de.juloc.jularr.core.app.player

import de.juloc.jularr.core.api.playbackextras.TvV1MarkerKinds
import de.juloc.jularr.core.api.playbackextras.TvV1PlaybackMarker
import de.juloc.jularr.core.api.playbackextras.TvV1PlaybackPreferences
import de.juloc.jularr.core.api.playbackextras.TvV1SkipModes
import de.juloc.jularr.core.model.ClientMediaSegment

/** The server's markers and the profile's skip choices, as the player uses them. */
object Markers {
    fun skipSegments(markers: List<TvV1PlaybackMarker>, preferences: TvV1PlaybackPreferences?): List<ClientMediaSegment> =
        markers.map { marker ->
            ClientMediaSegment(
                kind = when (marker.mediaMarkerKindTypeId) {
                    TvV1MarkerKinds.INTRO -> "intro"
                    TvV1MarkerKinds.CREDITS -> "credits"
                    TvV1MarkerKinds.RECAP -> "recap"
                    else -> "preview"
                },
                startMs = marker.startMs,
                endMs = marker.endMs,
                canSkip = modeFor(marker.mediaMarkerKindTypeId, preferences) != TvV1SkipModes.OFF,
            )
        }

    /** The segment a skip button stands for. */
    fun active(segments: List<ClientMediaSegment>, positionMs: Long): ClientMediaSegment? =
        segments.firstOrNull { it.canSkip && positionMs >= it.startMs && positionMs < it.endMs }

    fun automaticSkipTarget(
        positionMs: Long,
        markers: List<TvV1PlaybackMarker>,
        preferences: TvV1PlaybackPreferences?,
    ): Long? = markers.firstOrNull {
        modeFor(it.mediaMarkerKindTypeId, preferences) == TvV1SkipModes.AUTOMATIC && it.contains(positionMs)
    }?.endMs

    /** Where the credits begin, for the end card; null when the viewer switched credits skipping off. */
    fun creditsStart(markers: List<TvV1PlaybackMarker>, preferences: TvV1PlaybackPreferences?): Long? =
        markers.firstOrNull { it.mediaMarkerKindTypeId == TvV1MarkerKinds.CREDITS }?.startMs
            ?.takeIf { modeFor(TvV1MarkerKinds.CREDITS, preferences) != TvV1SkipModes.OFF }

    /** When the end card may show: from the credits on, else once the video has ended. */
    fun endCardDue(hasNext: Boolean, ended: Boolean, creditsStartMs: Long?, positionMs: Long, creditsWatched: Boolean): Boolean =
        hasNext && (ended || (!creditsWatched && creditsStartMs != null && positionMs >= creditsStartMs))

    private fun modeFor(kind: Int, preferences: TvV1PlaybackPreferences?): Int = when (kind) {
        TvV1MarkerKinds.INTRO, TvV1MarkerKinds.RECAP -> preferences?.introSkipModeTypeId ?: TvV1SkipModes.BUTTON
        TvV1MarkerKinds.CREDITS, TvV1MarkerKinds.PREVIEW -> preferences?.outroSkipModeTypeId ?: TvV1SkipModes.BUTTON
        else -> TvV1SkipModes.OFF
    }
}
