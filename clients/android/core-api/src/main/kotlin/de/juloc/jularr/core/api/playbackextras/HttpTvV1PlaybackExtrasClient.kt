package de.juloc.jularr.core.api.playbackextras

import de.juloc.jularr.core.api.DeviceTokenStore
import java.math.BigDecimal
import org.json.JSONArray
import org.json.JSONObject

/**
 * Authenticated, same-origin HTTP adapter for backend playback extras.
 *
 * A new instance MUST share the exact DeviceTokenStore object with pairing, TV catalog
 * and session clients. No persistent credential copy is held here.
 */
class HttpTvV1PlaybackExtrasClient(
    origin: String,
    tokens: DeviceTokenStore,
) : TvV1PlaybackExtrasClient {
    private val http = PlaybackHttp(origin, tokens)

    override suspend fun markers(mediaAssetId: Long): List<TvV1PlaybackMarker> =
        JSONArray(http.read("GET", TvV1PlaybackExtrasRoutes.markers(mediaAssetId)).text())
            .toTvExtrasList { tvPlaybackMarker() }

    override suspend fun chapters(mediaAssetId: Long): List<TvV1PlaybackChapter> =
        JSONArray(http.read("GET", TvV1PlaybackExtrasRoutes.chapters(mediaAssetId)).text())
            .toTvExtrasList { tvPlaybackChapter() }

    override suspend fun trickplay(mediaAssetId: Long): TvV1Trickplay =
        JSONObject(http.read("GET", TvV1PlaybackExtrasRoutes.trickplay(mediaAssetId)).text()).tvTrickplay()

    override suspend fun trickplaySheet(mediaAssetId: Long, sheetIndex: Int): ByteArray {
        val response = http.read(
            "GET",
            TvV1PlaybackExtrasRoutes.trickplaySheet(mediaAssetId, sheetIndex),
            limit = 12 * 1024 * 1024,
            accept = "image/jpeg, application/json",
        )
        require(response.mediaType == "image/jpeg") { "Unexpected trickplay sheet content type." }
        return response.body
    }

    override suspend fun tracks(mediaAssetId: Long): List<TvV1PlaybackTrack> =
        JSONArray(http.read("GET", TvV1PlaybackExtrasRoutes.tracks(mediaAssetId)).text())
            .toTvExtrasList { tvPlaybackTrack() }

    override suspend fun subtitleVtt(mediaAssetId: Long, key: String): String {
        val response = http.read("GET", TvV1PlaybackExtrasRoutes.subtitle(mediaAssetId, key), limit = 12 * 1024 * 1024)
        require(response.mediaType == "text/vtt") { "Unexpected subtitle content type." }
        return response.text()
    }

    override suspend fun preferences(): TvV1PlaybackPreferences =
        JSONObject(http.read("GET", TvV1PlaybackExtrasRoutes.Preferences).text()).tvPlaybackPreferences()

    override suspend fun savePreferences(update: TvV1PlaybackPreferencesUpdate): Boolean =
        JSONObject(http.read("PUT", TvV1PlaybackExtrasRoutes.Preferences, update.toJson()).text())
            .getBoolean("success")

    override suspend fun saveSpeed(speed: BigDecimal): Boolean {
        require(speed >= BigDecimal("0.25") && speed <= BigDecimal("4") && speed.scale() <= 2)
        return JSONObject(
            http.read("PUT", TvV1PlaybackExtrasRoutes.Speed, JSONObject().put("speed", speed)).text(),
        ).getBoolean("success")
    }
}
