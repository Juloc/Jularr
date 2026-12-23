package de.juloc.jularr.phone.player

import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import de.juloc.jularr.core.api.AppApiException
import de.juloc.jularr.core.api.catalog.TvWorkEpisodeV1
import de.juloc.jularr.core.api.playbackextras.TvV1PlaybackChapter
import de.juloc.jularr.core.api.playbackextras.TvV1PlaybackMarker
import de.juloc.jularr.core.api.playbackextras.TvV1PlaybackPreferences
import de.juloc.jularr.core.api.playbackextras.TvV1PlaybackTrack
import de.juloc.jularr.core.app.player.Neighbours
import de.juloc.jularr.core.model.ClientMediaSegment
import java.io.IOException

internal enum class PlayerError { OFFLINE, STORAGE, MISSING, OTHER }

/** What a failed session start means to the viewer: no answer, the storage, a file that is gone, or anything else. */
internal fun playerErrorOf(failure: Exception): PlayerError = when {
    failure is AppApiException && failure.code.startsWith("storage_") -> PlayerError.STORAGE
    failure is AppApiException && failure.code == "playback_file_missing" -> PlayerError.MISSING
    failure is IOException && failure !is AppApiException -> PlayerError.OFFLINE
    else -> PlayerError.OTHER
}

internal sealed interface PlayerPhase {
    /** [waking] is the try and the number of tries while the server wakes its storage. */
    data class Loading(val waking: Pair<Int, Int>? = null) : PlayerPhase
    data object Running : PlayerPhase
    data class Failed(val error: PlayerError) : PlayerPhase
}

/** Everything known about one file; a new one is made for each file, so nothing of the last one stays. */
internal class PlayerState(val assetId: Long) {
    var phase by mutableStateOf<PlayerPhase>(PlayerPhase.Loading())
    var playing by mutableStateOf(false)
    var buffering by mutableStateOf(false)
    var ended by mutableStateOf(false)

    /** Ticks twice a second: read it only where it is drawn. */
    var positionMs by mutableLongStateOf(0L)
    var durationMs by mutableLongStateOf(0L)

    var neighbours by mutableStateOf(Neighbours(null))
    var episodes by mutableStateOf<List<TvWorkEpisodeV1>>(emptyList())
    var markers by mutableStateOf<List<TvV1PlaybackMarker>>(emptyList())
    var chapters by mutableStateOf<List<TvV1PlaybackChapter>>(emptyList())
    var preferences by mutableStateOf<TvV1PlaybackPreferences?>(null)
    var tracks by mutableStateOf<List<TvV1PlaybackTrack>>(emptyList())
    var sheets by mutableStateOf<PreviewSheets?>(null)

    var audioKey by mutableStateOf<String?>(null)
    var subtitleKey by mutableStateOf<String?>(null)
    var subtitleShiftMs by mutableStateOf(0)
    /** The viewer's quality for this visit, and the one the session applies. */
    var quality by mutableStateOf<Int?>(null)
    var appliedQuality by mutableStateOf(0)
    var speed by mutableStateOf(1f)
    /** The profile's speed and sound language are set once. */
    var speedApplied = false

    var cue by mutableStateOf("")
    /** The first part of the chosen track is on its way; a failure to say once. */
    var subtitleLoading by mutableStateOf(false)
    var subtitleFailed by mutableStateOf(false)
    var videoRatio by mutableStateOf(16f / 9f)

    var skip by mutableStateOf<ClientMediaSegment?>(null)
    var endCard by mutableStateOf(false)
    var countdown by mutableStateOf<Int?>(null)

    val sync = PlayerSync()
}
