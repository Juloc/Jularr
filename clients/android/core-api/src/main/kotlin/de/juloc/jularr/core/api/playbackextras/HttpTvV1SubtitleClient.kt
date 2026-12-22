package de.juloc.jularr.core.api.playbackextras

import de.juloc.jularr.core.api.DeviceTokenStore
import org.json.JSONArray
import org.json.JSONObject
import java.io.InputStream

/** Pass the same [DeviceTokenStore] instance as the other TV clients. */
class HttpTvV1SubtitleClient(origin: String, tokens: DeviceTokenStore) : TvV1SubtitleClient {
    private val http = PlaybackHttp(origin, tokens)

    override suspend fun styledText(mediaAssetId: Long, key: String): ByteArray {
        val answer = http.read(
            "GET",
            TvV1PlaybackExtrasRoutes.styledSubtitle(mediaAssetId, key),
            limit = TEXT_LIMIT,
            accept = "text/x-ssa",
        )
        require(answer.mediaType == "text/x-ssa") { "Unexpected subtitle content type." }
        return answer.body
    }

    override suspend fun <T> pictures(mediaAssetId: Long, key: String, consume: (InputStream) -> T): T = http.stream(
        TvV1PlaybackExtrasRoutes.subtitlePictures(mediaAssetId, key),
        accept = "video/x-matroska",
        // The first request waits while the server takes the track out of the whole film.
        readTimeoutMs = PICTURES_TIMEOUT_MS,
        consume = consume,
    )

    override suspend fun fonts(mediaAssetId: Long): List<TvV1SubtitleFont> =
        JSONArray(http.read("GET", TvV1PlaybackExtrasRoutes.fonts(mediaAssetId)).text()).toSubtitleFonts()

    override suspend fun font(mediaAssetId: Long, index: Int): ByteArray =
        http.read("GET", TvV1PlaybackExtrasRoutes.font(mediaAssetId, index), limit = FONT_LIMIT, accept = "*/*").body

    override suspend fun saveTiming(mediaAssetId: Long, key: String, offsetMs: Int, tempo: Double) {
        http.read("PUT", TvV1PlaybackExtrasRoutes.subtitleSync(mediaAssetId, key), timingJson(offsetMs, tempo))
    }

    override suspend fun resetTiming(mediaAssetId: Long, key: String) {
        http.read("DELETE", TvV1PlaybackExtrasRoutes.subtitleSync(mediaAssetId, key))
    }

    override suspend fun saveChoice(mediaAssetId: Long, key: String?, secondKey: String?) {
        http.read("PUT", TvV1PlaybackExtrasRoutes.subtitleChoice(mediaAssetId), choiceJson(key, secondKey))
    }

    override suspend fun search(mediaAssetId: Long, language: String): List<TvV1SubtitleOffer> = JSONArray(
        http.read("POST", TvV1PlaybackExtrasRoutes.subtitleSearch(mediaAssetId), JSONObject().put("language", language)).text(),
    ).toSubtitleOffers()

    override suspend fun download(mediaAssetId: Long, offerId: String): String = JSONObject(
        http.read("POST", TvV1PlaybackExtrasRoutes.subtitleDownloads(mediaAssetId), JSONObject().put("offerId", offerId)).text(),
    ).getString("key")

    private companion object {
        const val TEXT_LIMIT = 12 * 1024 * 1024
        const val FONT_LIMIT = 40 * 1024 * 1024
        const val PICTURES_TIMEOUT_MS = 300_000
    }
}
