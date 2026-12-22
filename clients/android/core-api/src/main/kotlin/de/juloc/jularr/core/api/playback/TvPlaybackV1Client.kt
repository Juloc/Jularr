package de.juloc.jularr.core.api.playback

/** clean-start playback APIs use MediaAssetIds, not Work or WorkUnit IDs. */
data class TvPlaybackV1Plan(
    val playbackSessionId: String,
    val playbackModeTypeId: Int,
    val streamUrl: String,
    val resumePositionMs: Long,
    val durationMs: Long?,
    val audioStreamIndex: Int?,
    val quality: Int,
    val isReduced: Boolean,
    /** The audio sync this session applies: what was sent, else what the server remembered for the file. */
    val audioOffsetMs: Int = 0,
    val audioTempo: Double = 1.0,
)

data class TvPlaybackV1Capabilities(
    val containers: List<String>,
    val videoCodecs: List<String>,
    val audioCodecs: List<String>,
    /** The most sound channels the output takes; null asks the server for stereo. */
    val maxAudioChannels: Int? = null,
)

/** The sound runs [offsetMs] later than the picture and [tempo] times as fast as the file says. */
data class TvPlaybackV1AudioSync(val offsetMs: Int, val tempo: Double)

interface TvPlaybackV1Client {
    suspend fun start(
        mediaAssetId: Long,
        capabilities: TvPlaybackV1Capabilities,
        audioStreamIndex: Int? = null,
        /** Null sync lets the server apply what it remembered for this file. */
        audioSync: TvPlaybackV1AudioSync? = null,
        /** The server's PlaybackQuality id; null follows the device's setting. */
        quality: Int? = null,
    ): TvPlaybackV1Plan
    /** Forgets the audio sync remembered for this file. */
    suspend fun resetAudioSync(mediaAssetId: Long)
    suspend fun update(
        playbackSessionId: String,
        positionMs: Long,
        durationMs: Long?,
        isEnded: Boolean,
        isCompleted: Boolean,
    )
}
