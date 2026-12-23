package de.juloc.jularr.core.api.playbackextras

import de.juloc.jularr.core.api.AppApiRoutes
import de.juloc.jularr.core.api.DeviceTokenStore
import de.juloc.jularr.core.api.appApiException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.runInterruptible
import kotlinx.coroutines.withContext
import org.json.JSONObject
import java.io.ByteArrayOutputStream
import java.io.InputStream
import java.net.HttpURLConnection
import java.net.URI

/** Present while an answer holds only a part of a subtitle track: up to where it reaches. */
private const val SUBTITLE_UNTIL_HEADER = "Jularr-Subtitle-Until"

private fun HttpURLConnection.subtitleUntilMs(): Long? = getHeaderField(SUBTITLE_UNTIL_HEADER)?.toLongOrNull()

internal class PlaybackAnswer(val body: ByteArray, val mediaType: String?, val untilMs: Long? = null) {
    fun text(): String = body.toString(Charsets.UTF_8)
}

/**
 * The authenticated, same-origin calls of the playback extras.
 *
 * A stale 401 cannot log out a newer profile/rotation, and an old successful response
 * cannot roll the token back. Retry a stale unauthorized response once with the new token.
 * Do not follow redirects: the Authorization header must never reach another origin.
 */
internal class PlaybackHttp(origin: String, private val tokens: DeviceTokenStore) {
    private val serverOrigin: URI = URI(origin.trim().trimEnd('/')).also { uri ->
        require(uri.scheme == "http" || uri.scheme == "https")
        require(!uri.host.isNullOrBlank() && uri.rawUserInfo == null && uri.rawQuery == null && uri.rawFragment == null)
        require(uri.rawPath.isNullOrBlank() || uri.rawPath == "/")
    }

    suspend fun read(
        method: String,
        path: String,
        json: JSONObject? = null,
        limit: Int = 4 * 1024 * 1024,
        accept: String = "application/json, text/vtt",
        readTimeoutMs: Int = READ_TIMEOUT_MS,
    ): PlaybackAnswer = call(method, path, json, accept, readTimeoutMs) { connection, body ->
        PlaybackAnswer(
            body.readBounded(limit),
            connection.contentType?.substringBefore(';')?.trim()?.lowercase(),
            connection.subtitleUntilMs(),
        )
    }

    /** Hands the answer's body to [consume] while it arrives. */
    suspend fun <T> stream(path: String, accept: String, readTimeoutMs: Int, consume: (InputStream, untilMs: Long?) -> T): T =
        call("GET", path, null, accept, readTimeoutMs) { connection, body -> consume(body, connection.subtitleUntilMs()) }

    private suspend fun <T> call(
        method: String,
        path: String,
        json: JSONObject?,
        accept: String,
        readTimeoutMs: Int,
        success: (HttpURLConnection, InputStream) -> T,
    ): T = withContext(Dispatchers.IO) {
        runInterruptible {
            for (attempt in 0..1) {
                val sent = tokens.current
                check(!sent.isNullOrBlank()) { "TV is not paired with a Jularr server." }
                val conn = (serverOrigin.resolve(path).toURL().openConnection() as HttpURLConnection).apply {
                    requestMethod = method
                    instanceFollowRedirects = false
                    connectTimeout = 15_000
                    readTimeout = readTimeoutMs
                    setRequestProperty("Authorization", "Bearer $sent")
                    setRequestProperty("Accept", accept)
                    if (json != null) {
                        doOutput = true
                        setRequestProperty("Content-Type", "application/json")
                    }
                }
                try {
                    json?.let { payload ->
                        conn.outputStream.use { it.write(payload.toString().toByteArray(Charsets.UTF_8)) }
                    }
                    val status = conn.responseCode
                    val replaced = synchronized(tokens) {
                        val newer = tokens.current != sent
                        if (!newer) {
                            if (status == HttpURLConnection.HTTP_UNAUTHORIZED) {
                                tokens.clear()
                            } else if (status in 200..299) {
                                tokens.update(conn.getHeaderField(AppApiRoutes.DeviceTokenHeader))
                            }
                        }
                        newer
                    }
                    if (status == HttpURLConnection.HTTP_UNAUTHORIZED && replaced && attempt == 0 && tokens.current != null) {
                        continue
                    }
                    if (status !in 200..299) {
                        val body = conn.errorStream?.use { it.readBounded(ERROR_LIMIT) } ?: ByteArray(0)
                        throw appApiException(status, body.toString(Charsets.UTF_8))
                    }
                    // 204 has no body.
                    return@runInterruptible conn.inputStream.use { success(conn, it) }
                } finally {
                    conn.disconnect()
                }
            }
            error("Playback extras request did not complete.")
        }
    }

    private fun InputStream.readBounded(limit: Int): ByteArray {
        val result = ByteArrayOutputStream()
        val buffer = ByteArray(8192)
        while (true) {
            val count = read(buffer)
            if (count == -1) break
            if (count == 0) continue
            check(result.size().toLong() + count <= limit) { "Playback extras response exceeds size limit." }
            result.write(buffer, 0, count)
        }
        return result.toByteArray()
    }

    private companion object {
        const val READ_TIMEOUT_MS = 30_000
        const val ERROR_LIMIT = 64 * 1024
    }
}
