package de.juloc.jularr.core.api.playbackextras

import org.json.JSONArray
import org.json.JSONObject
import java.io.InputStream

/** A font attached to the video file, for styled subtitles. */
data class TvV1SubtitleFont(val index: Int, val name: String, val sizeBytes: Long)

/** A subtitle another source offers for this file. */
data class TvV1SubtitleOffer(
    val id: String,
    val provider: String,
    val language: String,
    val releaseName: String,
    val isHearingImpaired: Boolean,
    val downloads: Int,
)

/**
 * A subtitle track, or while the server is still taking it out of the film only the part around the asked position:
 * [untilMs] is where that part ends, null for the whole track.
 */
class TvV1SubtitlePart<T>(val value: T, val untilMs: Long?)

/**
 * What the subtitle player needs from the server beyond the track list. A server older than these calls answers 404;
 * the app then leaves that one function out.
 */
interface TvV1SubtitleClient {
    /** The text of a track as WebVTT, around [positionMs] of the track's own time while the whole is not ready. */
    suspend fun text(mediaAssetId: Long, key: String, positionMs: Long): TvV1SubtitlePart<String>

    /** The text of a styled track as the file has it (ASS or SSA). */
    suspend fun styledText(mediaAssetId: Long, key: String, positionMs: Long): TvV1SubtitlePart<ByteArray>

    /** A picture track (PGS, VobSub) alone as Matroska, handed to [consume] while it arrives. */
    suspend fun <T> pictures(mediaAssetId: Long, key: String, positionMs: Long, consume: (InputStream) -> T): TvV1SubtitlePart<T>

    suspend fun fonts(mediaAssetId: Long): List<TvV1SubtitleFont>
    suspend fun font(mediaAssetId: Long, index: Int): ByteArray

    suspend fun saveTiming(mediaAssetId: Long, key: String, offsetMs: Int, tempo: Double)
    suspend fun resetTiming(mediaAssetId: Long, key: String)

    /** Null keys mean "off". */
    suspend fun saveChoice(mediaAssetId: Long, key: String?, secondKey: String?)

    suspend fun search(mediaAssetId: Long, language: String): List<TvV1SubtitleOffer>

    /** The key of the new track. */
    suspend fun download(mediaAssetId: Long, offerId: String): String
}

internal fun JSONArray.toSubtitleFonts(): List<TvV1SubtitleFont> =
    toTvExtrasList { TvV1SubtitleFont(getInt("index"), getString("name"), getLong("sizeBytes")) }

internal fun JSONArray.toSubtitleOffers(): List<TvV1SubtitleOffer> = toTvExtrasList {
    TvV1SubtitleOffer(
        id = getString("id"),
        provider = optString("provider"),
        language = optString("language"),
        releaseName = optString("releaseName"),
        isHearingImpaired = optBoolean("isHearingImpaired"),
        downloads = optInt("downloads"),
    )
}

internal fun timingJson(offsetMs: Int, tempo: Double): JSONObject = JSONObject().put("offsetMs", offsetMs).put("tempo", tempo)

internal fun choiceJson(key: String?, secondKey: String?): JSONObject =
    JSONObject().put("key", key ?: JSONObject.NULL).put("secondKey", secondKey ?: JSONObject.NULL)
