package de.juloc.jularr.core.app.storage

import de.juloc.jularr.core.model.InstanceCapabilities
import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject

/**
 * The rights the server last gave an account, so the next start can open at once and ask again in the background.
 * It holds names of modules and permissions only, never a token.
 */
object CapabilitiesCodec {
    private const val VERSION = 1

    fun encode(key: String, capabilities: InstanceCapabilities): String = JSONObject()
        .put("version", VERSION)
        .put("key", key)
        .put("permissions", JSONArray(capabilities.permissions))
        .put("modules", JSONArray(capabilities.modules))
        .toString()

    fun decode(key: String, text: String): InstanceCapabilities? = try {
        val root = JSONObject(text)
        if (root.getInt("version") != VERSION || root.getString("key") != key) {
            null
        } else {
            InstanceCapabilities(root.getJSONArray("permissions").strings(), root.getJSONArray("modules").strings())
        }
    } catch (_: JSONException) {
        null
    }

    private fun JSONArray.strings(): List<String> = List(length()) { getString(it) }
}

class CapabilitiesStore(private val files: JsonFiles) {
    fun read(key: String): InstanceCapabilities? = files.read(fileOf(key))?.let { CapabilitiesCodec.decode(key, it) }

    fun write(key: String, capabilities: InstanceCapabilities) {
        files.write(fileOf(key), CapabilitiesCodec.encode(key, capabilities))
    }

    fun deleteAll() = files.deleteAll()

    private fun fileOf(key: String) = "capabilities-$key.json"
}
