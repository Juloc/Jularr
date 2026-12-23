package de.juloc.jularr.phone.settings

import androidx.annotation.StringRes
import de.juloc.jularr.R
import de.juloc.jularr.core.api.playbackextras.TvV1SkipModes
import de.juloc.jularr.core.api.playbackextras.TvV1SubtitleModes

/** The server decides, by what the device can play. */
internal const val AUTOMATIC_QUALITY = 1

/** The server's picture qualities: automatic, original, high, data saver. */
internal val Qualities = listOf(AUTOMATIC_QUALITY, 2, 3, 4)

internal val Speeds = listOf(0.5, 0.75, 1.0, 1.25, 1.5, 2.0)

@StringRes
internal fun qualityName(quality: Int): Int = when (quality) {
    2 -> R.string.mobile_quality_original
    3 -> R.string.mobile_quality_high
    4 -> R.string.mobile_quality_saver
    else -> R.string.mobile_quality_automatic
}

@StringRes
internal fun skipName(mode: Int): Int = when (mode) {
    TvV1SkipModes.OFF -> R.string.mobile_skip_off
    TvV1SkipModes.AUTOMATIC -> R.string.mobile_skip_automatic
    else -> R.string.mobile_skip_button
}

@StringRes
internal fun subtitleModeName(mode: Int): Int = when (mode) {
    TvV1SubtitleModes.OFF -> R.string.mobile_subtitles_off
    TvV1SubtitleModes.FORCED_ONLY -> R.string.mobile_subtitles_forced
    TvV1SubtitleModes.ALWAYS -> R.string.mobile_subtitles_always
    else -> R.string.mobile_subtitles_foreign
}
