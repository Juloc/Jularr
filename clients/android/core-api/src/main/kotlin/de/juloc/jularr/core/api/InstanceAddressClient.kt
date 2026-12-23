package de.juloc.jularr.core.api

import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.runInterruptible
import org.json.JSONObject
import java.net.HttpURLConnection
import java.net.URL

/** Asks a server for the address it is reached at from outside. Public: it needs and sends no token. */
class InstanceAddressClient(private val timeoutMs: Int = 4_000) {
    /** The address set by the administrator, or null when none is set. Throws when no Jularr answers at [origin]. */
    suspend fun publicUrl(origin: String): String? = runInterruptible(Dispatchers.IO) {
        val connection = URL(origin.trimEnd('/') + Route).openConnection() as HttpURLConnection
        try {
            connection.connectTimeout = timeoutMs
            connection.readTimeout = timeoutMs
            connection.instanceFollowRedirects = false
            connection.setRequestProperty("Accept", "application/json")
            val status = connection.responseCode
            if (status !in 200..299) throw appApiException(status, "")
            val answer = JSONObject(connection.inputStream.bufferedReader(Charsets.UTF_8).use { it.readText() })
            if (answer.isNull("publicUrl")) null else answer.getString("publicUrl").takeIf(String::isNotBlank)
        } finally {
            connection.disconnect()
        }
    }

    private companion object {
        const val Route = "/api/v1/instance/presentation"
    }
}
