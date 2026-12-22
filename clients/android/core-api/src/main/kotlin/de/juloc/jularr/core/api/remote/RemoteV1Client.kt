package de.juloc.jularr.core.api.remote

import de.juloc.jularr.core.api.AppApiRoutes
import de.juloc.jularr.core.api.DeviceTokenStore
import de.juloc.jularr.core.api.appApiException
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.async
import kotlinx.coroutines.coroutineScope
import org.json.JSONArray
import org.json.JSONObject
import java.net.HttpURLConnection
import java.net.URI
import java.net.URL
import java.util.UUID

/** A Jularr TV of the same account. [hasPlayer]: it is open and its player is on, running or paused. */
data class RemoteTvV1(val id: String, val name: String, val isOpen: Boolean, val isAllowed: Boolean, val hasPlayer: Boolean)

/** One press or choice. The same [id] twice is one command. [toString] leaves out what was typed. */
data class RemoteCommandV1(
    val id: String,
    val type: String,
    val key: String? = null,
    val positionMs: Long? = null,
    val trackKey: String? = null,
    val text: String? = null,
) {
    override fun toString(): String = "RemoteCommandV1(id=$id, type=$type, key=$key, positionMs=$positionMs, trackKey=$trackKey)"
}

data class RemoteTrackV1(val key: String, val name: String, val language: String?, val isSelected: Boolean)

data class RemoteChapterV1(val startMs: Long, val title: String?)

/** What the TV last reported. [textValue] is null while no text field is open there. */
data class RemoteStateV1(
    val revision: Long,
    val screen: String,
    val title: String? = null,
    val subtitle: String? = null,
    val workId: Long? = null,
    val mediaAssetId: Long? = null,
    val isPlaying: Boolean = false,
    val positionMs: Long = 0,
    val durationMs: Long? = null,
    val speed: Float = 1f,
    val hasPrevious: Boolean = false,
    val hasNext: Boolean = false,
    val audioTracks: List<RemoteTrackV1> = emptyList(),
    val subtitleTracks: List<RemoteTrackV1> = emptyList(),
    val chapters: List<RemoteChapterV1> = emptyList(),
    val textValue: String? = null,
) {
    val onPlayer: Boolean get() = screen == "player"

    override fun toString(): String = "RemoteStateV1(revision=$revision, screen=$screen, isPlaying=$isPlaying)"
}

data class RemoteLaunchV1(val isDelivered: Boolean, val isExpired: Boolean)

/** Shown for a TV that never told its name. */
private const val UNNAMED = "TV"

interface RemoteV1Client {
    suspend fun tvs(): List<RemoteTvV1>
    suspend fun send(tvId: String, command: RemoteCommandV1)

    /** Answers at once unless the TV's state still has the revision [after], else when it changes or after [waitSeconds]. */
    suspend fun state(tvId: String, after: Long?, waitSeconds: Int): RemoteStateV1

    /** Starts a file on an open TV ("Play on TV") and returns the launch to follow. */
    suspend fun startLaunch(tvId: String, mediaAssetId: Long): String
    suspend fun launch(launchId: String): RemoteLaunchV1
}

/**
 * The phone's side of the remote, with the device's bearer token. A cancelled call closes its connection, so a waiting
 * question ends at once.
 */
class HttpRemoteV1Client(origin: String, private val tokens: DeviceTokenStore) : RemoteV1Client {
    private val originUri = URI(origin.trim().trimEnd('/')).also {
        require((it.scheme == "http" || it.scheme == "https") && !it.host.isNullOrBlank() &&
            it.rawUserInfo == null && it.rawQuery == null && it.rawFragment == null &&
            (it.rawPath.isNullOrEmpty() || it.rawPath == "/"))
    }

    override suspend fun tvs(): List<RemoteTvV1> = request("GET", "/api/v1/remote/tvs") { body ->
        JSONArray(body).objects { RemoteTvV1(
            getString("id"), text("name") ?: UNNAMED, getBoolean("isOpen"), optBoolean("isAllowed", true), optBoolean("hasPlayer"),
        ) }
    }

    override suspend fun send(tvId: String, command: RemoteCommandV1) {
        val body = JSONObject().put("id", command.id).put("type", command.type)
        command.key?.let { body.put("key", it) }
        command.positionMs?.let { body.put("positionMs", it) }
        // For subtitles "no track" is a choice of its own, so it is sent as null.
        if (command.type == "subtitle") body.put("trackKey", command.trackKey ?: JSONObject.NULL)
        else command.trackKey?.let { body.put("trackKey", it) }
        command.text?.let { body.put("text", it) }
        request("POST", "${tvRoute(tvId)}/commands", body) { }
    }

    override suspend fun state(tvId: String, after: Long?, waitSeconds: Int): RemoteStateV1 = request(
        "GET", "${tvRoute(tvId)}/state?waitSeconds=$waitSeconds${after?.let { "&after=$it" }.orEmpty()}", readTimeoutMs = (waitSeconds + 10) * 1000,
    ) { JSONObject(it).state() }

    override suspend fun startLaunch(tvId: String, mediaAssetId: Long): String = request(
        "POST", "/api/v1/playback/tvs/${UUID.fromString(tvId)}/launches", JSONObject().put("mediaAssetId", mediaAssetId),
    ) { UUID.fromString(JSONObject(it).getString("id")).toString() }

    override suspend fun launch(launchId: String): RemoteLaunchV1 =
        request("GET", "/api/v1/playback/launches/${UUID.fromString(launchId)}") {
            val value = JSONObject(it)
            RemoteLaunchV1(value.getBoolean("isDelivered"), value.getBoolean("isExpired"))
        }

    private fun tvRoute(tvId: String) = "/api/v1/remote/tvs/${UUID.fromString(tvId)}"

    private fun JSONObject.state() = RemoteStateV1(
        revision = getLong("revision"),
        screen = text("screen") ?: "browse",
        title = text("title"),
        subtitle = text("subtitle"),
        workId = number("workId"),
        mediaAssetId = number("mediaAssetId"),
        isPlaying = optBoolean("isPlaying"),
        positionMs = number("positionMs") ?: 0,
        durationMs = number("durationMs"),
        speed = optDouble("speed", 1.0).toFloat().takeIf { it > 0f } ?: 1f,
        hasPrevious = optBoolean("hasPrevious"),
        hasNext = optBoolean("hasNext"),
        audioTracks = tracks("audioTracks"),
        subtitleTracks = tracks("subtitleTracks"),
        chapters = optJSONArray("chapters")?.objects { RemoteChapterV1(getLong("startMs"), text("title")) }.orEmpty(),
        textValue = optJSONObject("textInput")?.let { it.text("value").orEmpty() },
    )

    private fun JSONObject.tracks(name: String): List<RemoteTrackV1> = optJSONArray(name)?.objects {
        RemoteTrackV1(getString("key"), text("name") ?: getString("key"), text("language"), optBoolean("isSelected"))
    }.orEmpty()

    private fun JSONObject.text(name: String): String? = if (isNull(name)) null else optString(name)

    private fun JSONObject.number(name: String): Long? = if (isNull(name)) null else getLong(name)

    private fun <T> JSONArray.objects(read: JSONObject.() -> T): List<T> = (0 until length()).map { getJSONObject(it).read() }

    /** Sends and parses off the calling thread. */
    private suspend fun <T> request(
        method: String,
        route: String,
        body: JSONObject? = null,
        readTimeoutMs: Int = 5_000,
        parse: (String) -> T,
    ): T = coroutineScope {
        val credential = checkNotNull(tokens.current) { "The device token is unavailable." }
        val connection = URL(originUri.toString() + route).openConnection() as HttpURLConnection
        val call = async(Dispatchers.IO) {
            try {
                connection.requestMethod = method
                connection.connectTimeout = 4_000
                connection.readTimeout = readTimeoutMs
                connection.instanceFollowRedirects = false
                connection.setRequestProperty("Accept", "application/json")
                connection.setRequestProperty("Authorization", "Bearer $credential")
                if (body != null) {
                    connection.doOutput = true
                    connection.setRequestProperty("Content-Type", "application/json")
                    connection.outputStream.use { it.write(body.toString().toByteArray(Charsets.UTF_8)) }
                }
                val status = connection.responseCode
                val content = (if (status in 200..299) connection.inputStream else connection.errorStream)
                    ?.bufferedReader(Charsets.UTF_8)?.use { it.readText() }.orEmpty()
                // The store belongs to one account. Another call may have renewed the token meanwhile; this one's is then old.
                synchronized(tokens) {
                    check(tokens.current != null) { "The account was signed out." }
                    if (tokens.current == credential) {
                        if (status == 401) tokens.clear()
                        else if (status in 200..299) tokens.update(connection.getHeaderField(AppApiRoutes.DeviceTokenHeader))
                    }
                }
                if (status !in 200..299) throw appApiException(status, content)
                // The answer was read to its end, so the connection stays open and the next press needs no new one.
                parse(content)
            } catch (failure: Throwable) {
                connection.disconnect()
                throw failure
            }
        }
        try {
            call.await()
        } catch (cancel: CancellationException) {
            connection.disconnect()
            throw cancel
        }
    }
}
