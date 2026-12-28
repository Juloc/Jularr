package de.juloc.jularr.core.api.playbackextras

import de.juloc.jularr.core.api.DeviceTokenStore
import org.json.JSONArray
import org.json.JSONObject
import java.io.InputStream

/** Pass the same [DeviceTokenStore] instance as the other TV clients. */
class HttpTvV1SubtitleClient(origin: String, tokens: DeviceTokenStore) : TvV1SubtitleClient {
    private val http = PlaybackHttp(origin, tokens)

    override suspend fun text(mediaAssetId: Long, key: String, positionMs: Long): TvV1SubtitlePart<String> {
        val answer = read(TvV1PlaybackExtrasRoutes.subtitle(mediaAssetId, key), positionMs, "text/vtt")
        return TvV1SubtitlePart(answer.text(), answer.untilMs)
    }

    override suspend fun styledText(mediaAssetId: Long, key: String, positionMs: Long): TvV1SubtitlePart<ByteArray> {
        val answer = read(TvV1PlaybackExtrasRoutes.styledSubtitle(mediaAssetId, key), positionMs, "text/x-ssa")
        return TvV1SubtitlePart(answer.body, answer.untilMs)
    }

    override suspend fun <T> pictures(
        mediaAssetId: Long,
        key: String,
        positionMs: Long,
        consume: (InputStream) -> T,
    ): TvV1SubtitlePart<T> = http.stream(
        at(TvV1PlaybackExtrasRoutes.subtitlePictures(mediaAssetId, key), positionMs),
        accept = "video/x-matroska",
        // An older server first takes the track out of the whole film.
        readTimeoutMs = PICTURES_TIMEOUT_MS,
    ) { stream, untilMs -> TvV1SubtitlePart(consume(stream), untilMs) }

    private suspend fun read(path: String, positionMs: Long, type: String): PlaybackAnswer {
        val answer = http.read("GET", at(path, positionMs), limit = TEXT_LIMIT, accept = type, readTimeoutMs = TEXT_TIMEOUT_MS)
        require(answer.mediaType == type) { "Unexpected subtitle content type." }
        return answer
    }

    private fun at(path: String, positionMs: Long): String =
        path + (if ('?' in path) "&" else "?") + "positionMs=" + positionMs.coerceAtLeast(0)

    override suspend fun fonts(mediaAssetId: Long): List<TvV1SubtitleFont> =
        // The server may first have to take them out of the film.
        JSONArray(http.read("GET", TvV1PlaybackExtrasRoutes.fonts(mediaAssetId), readTimeoutMs = FONTS_TIMEOUT_MS).text()).toSubtitleFonts()

    override suspend fun font(mediaAssetId: Long, index: Int): ByteArray =
        http.read(
            "GET",
            TvV1PlaybackExtrasRoutes.font(mediaAssetId, index),
            limit = FONT_LIMIT,
            accept = "*/*",
            readTimeoutMs = FONTS_TIMEOUT_MS,
        ).body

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
        const val TEXT_TIMEOUT_MS = 120_000
        const val FONTS_TIMEOUT_MS = 120_000
        const val PICTURES_TIMEOUT_MS = 300_000
    }
}
