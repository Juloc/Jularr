package de.juloc.jularr.core.api.playback

import de.juloc.jularr.core.api.AppApiRoutes
import de.juloc.jularr.core.api.DeviceTokenStore
import de.juloc.jularr.core.api.appApiException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.async
import kotlinx.coroutines.launch
import org.json.JSONArray
import org.json.JSONObject
import java.net.HttpURLConnection
import java.net.URI
import java.util.UUID

/** One press or change of a phone; which optional value counts depends on [type]. [text] is what the person typed: never log it. */
class TvRemoteCommandV1(
    val id: String,
    val type: String,
    val key: String? = null,
    val positionMs: Long? = null,
    val trackKey: String? = null,
    val text: String? = null,
)

data class TvRemoteNextV1(val commands: List<TvRemoteCommandV1>, val launch: TvLaunchV1?)

data class TvRemoteTrackV1(val key: String, val name: String, val language: String?, val isSelected: Boolean)

data class TvRemoteChapterV1(val startMs: Long, val title: String?)

/** What the TV shows right now; [textInput] is the text of the focused search field, null without one. */
data class TvRemoteStateV1(
    val screen: String = SCREEN_BROWSE,
    val title: String? = null,
    val subtitle: String? = null,
    val workId: Long? = null,
    val mediaAssetId: Long? = null,
    val isPlaying: Boolean = false,
    val positionMs: Long? = null,
    val durationMs: Long? = null,
    val speed: Float = 1f,
    val hasPrevious: Boolean = false,
    val hasNext: Boolean = false,
    val audioTracks: List<TvRemoteTrackV1> = emptyList(),
    val subtitleTracks: List<TvRemoteTrackV1> = emptyList(),
    val chapters: List<TvRemoteChapterV1> = emptyList(),
    val textInput: String? = null,
) {
    // The default toString of a data class would put the typed text into a log.
    override fun toString(): String = "TvRemoteStateV1(screen=$screen)"

    companion object {
        const val SCREEN_BROWSE = "browse"
        const val SCREEN_PLAYER = "player"
    }
}

interface TvRemoteV1Client {
    /** Waits up to [waitSeconds] for commands of a phone or a "Play on TV" launch; asking also lists this TV as open. */
    suspend fun next(isAllowed: Boolean, waitSeconds: Int): TvRemoteNextV1

    suspend fun report(state: TvRemoteStateV1)
}

/** The phone remote of /api/v1/remote with the TV's device bearer. Cancelling a call closes its connection. */
class HttpTvRemoteV1Client(origin: String, private val tokens: DeviceTokenStore) : TvRemoteV1Client {
    private val server: URI = URI(origin.trim().trimEnd('/')).also {
        require((it.scheme == "http" || it.scheme == "https") && !it.host.isNullOrBlank() &&
            it.rawUserInfo == null && it.rawQuery == null && it.rawFragment == null &&
            (it.rawPath.isNullOrEmpty() || it.rawPath == "/"))
    }

    private val io = CoroutineScope(SupervisorJob() + Dispatchers.IO)

    override suspend fun next(isAllowed: Boolean, waitSeconds: Int): TvRemoteNextV1 {
        val answer = call("POST", "/api/v1/remote/next", JSONObject().put("isAllowed", isAllowed).put("waitSeconds", waitSeconds))
        val commands = answer.getJSONArray("commands")
        val launch = answer.optJSONObject("launch")
        return TvRemoteNextV1(
            commands = (0 until commands.length()).map { command(commands.getJSONObject(it)) },
            launch = launch?.let {
                val assetId = it.getLong("mediaAssetId")
                require(assetId > 0) { "Invalid launch asset." }
                TvLaunchV1(UUID.fromString(it.getString("id")).toString(), assetId)
            },
        )
    }

    override suspend fun report(state: TvRemoteStateV1) {
        call("PUT", "/api/v1/remote/state", body(state))
    }

    private fun command(value: JSONObject) = TvRemoteCommandV1(
        id = value.getString("id"),
        type = value.getString("type"),
        key = value.text("key"),
        positionMs = if (value.isNull("positionMs")) null else value.getLong("positionMs"),
        trackKey = value.text("trackKey"),
        text = value.text("text"),
    )

    private fun JSONObject.text(name: String): String? = if (isNull(name)) null else getString(name)

    // The limits are the server's; a report over them would be refused as a whole.
    private fun body(state: TvRemoteStateV1): JSONObject = JSONObject()
        .put("screen", state.screen)
        .put("title", orNull(state.title?.cut(TITLE)))
        .put("subtitle", orNull(state.subtitle?.cut(TITLE)))
        .put("workId", orNull(state.workId?.takeIf { it > 0 }))
        .put("mediaAssetId", orNull(state.mediaAssetId?.takeIf { it > 0 }))
        .put("isPlaying", state.isPlaying)
        .put("positionMs", orNull(state.positionMs?.coerceIn(0, MAX_POSITION)))
        .put("durationMs", orNull(state.durationMs?.coerceIn(0, MAX_POSITION)))
        .put("speed", state.speed.toString().toBigDecimal())
        .put("hasPrevious", state.hasPrevious)
        .put("hasNext", state.hasNext)
        .put("audioTracks", tracks(state.audioTracks.take(AUDIO_TRACKS)))
        .put("subtitleTracks", tracks(state.subtitleTracks.take(SUBTITLE_TRACKS)))
        .put("chapters", JSONArray(state.chapters.take(CHAPTERS).map {
            JSONObject().put("startMs", it.startMs.coerceIn(0, MAX_POSITION)).put("title", orNull(it.title?.cut(TITLE)))
        }))
        .put("textInput", orNull(state.textInput?.let { JSONObject().put("value", it.cut(TEXT)) }))

    private fun tracks(tracks: List<TvRemoteTrackV1>) = JSONArray(tracks.map {
        JSONObject().put("key", it.key).put("name", it.name.cut(TRACK_NAME)).put("language", orNull(it.language))
            .put("isSelected", it.isSelected)
    })

    private fun orNull(value: Any?): Any = value ?: JSONObject.NULL

    /** At most [limit] characters, never half of a surrogate pair. */
    private fun String.cut(limit: Int): String =
        if (length <= limit) this else substring(0, if (this[limit - 1].isHighSurrogate()) limit - 1 else limit)

    private suspend fun call(method: String, route: String, body: JSONObject): JSONObject {
        for (attempt in 0..1) {
            val sent = checkNotNull(tokens.current) { "TV device token is unavailable." }
            val (status, content) = exchange(method, route, body, sent)
            if (status in 200..299) return JSONObject(content)
            // The token can rotate while a call waits: a refusal of the old one says nothing about the new one.
            val rotated = tokens.current != null && tokens.current != sent
            if (status != HttpURLConnection.HTTP_UNAUTHORIZED || !rotated || attempt > 0) throw appApiException(status, content)
        }
        error("Unreachable")
    }

    // A blocked read ignores interrupts, so the call does not wait for its thread: cancelled, it returns at once and
    // closes the connection; the read ends with it, at the latest after the read timeout.
    private suspend fun exchange(method: String, route: String, body: JSONObject, sent: String): Pair<Int, String> {
        val connection = server.resolve(route).toURL().openConnection() as HttpURLConnection
        val call = io.async { send(connection, method, body, sent) }
        try {
            return call.await()
        } finally {
            if (!call.isCompleted) io.launch { connection.disconnect() }
        }
    }

    private fun send(connection: HttpURLConnection, method: String, body: JSONObject, sent: String): Pair<Int, String> =
        try {
            connection.requestMethod = method
            connection.instanceFollowRedirects = false
            connection.connectTimeout = CONNECT_TIMEOUT_MS
            connection.readTimeout = READ_TIMEOUT_MS
            connection.setRequestProperty("Accept", "application/json")
            connection.setRequestProperty("Authorization", "Bearer $sent")
            connection.setRequestProperty("Content-Type", "application/json")
            connection.doOutput = true
            connection.outputStream.use { it.write(body.toString().toByteArray(Charsets.UTF_8)) }
            val status = connection.responseCode
            val content = (if (status in 200..299) connection.inputStream else connection.errorStream)
                ?.bufferedReader(Charsets.UTF_8)?.use { it.readText() }.orEmpty()
            synchronized(tokens) {
                if (tokens.current == sent) {
                    if (status == HttpURLConnection.HTTP_UNAUTHORIZED) tokens.clear()
                    else if (status in 200..299) tokens.update(connection.getHeaderField(AppApiRoutes.DeviceTokenHeader))
                }
            }
            status to content
        } finally {
            connection.disconnect()
        }

    private companion object {
        const val CONNECT_TIMEOUT_MS = 10_000
        /** Longer than the longest wait of the server (25 s). */
        const val READ_TIMEOUT_MS = 35_000
        const val TITLE = 500
        const val TRACK_NAME = 200
        const val TEXT = 500
        const val AUDIO_TRACKS = 100
        const val SUBTITLE_TRACKS = 200
        const val CHAPTERS = 500
        const val MAX_POSITION = 864_000_000L
    }
}
