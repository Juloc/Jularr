package de.juloc.jularr.tv

import de.juloc.jularr.core.model.InstanceCapabilities
import kotlinx.coroutines.CancellationException
import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject
import java.io.IOException

/**
 * The rights the server last gave this account, so the next start can open at once and ask again in the background.
 * It holds names of modules and permissions only, never a token.
 */
internal object TvCapabilitiesCodec {
    const val VERSION = 1

    fun encode(key: String, capabilities: InstanceCapabilities): String = JSONObject()
        .put("version", VERSION)
        .put("key", key)
        .put("permissions", JSONArray(capabilities.permissions))
        .put("modules", JSONArray(capabilities.modules))
        .toString()

    fun decode(key: String, text: String): InstanceCapabilities? = try {
        val root = JSONObject(text)
        if (root.getInt("version") != VERSION || root.getString("key") != key) null
        else InstanceCapabilities(root.getJSONArray("permissions").strings(), root.getJSONArray("modules").strings())
    } catch (_: JSONException) {
        null
    }

    private fun JSONArray.strings(): List<String> = List(length()) { getString(it) }
}

class TvCapabilitiesStore internal constructor(private val files: TvJsonFiles) {
    internal fun read(key: String): InstanceCapabilities? = files.read(fileOf(key))?.let { TvCapabilitiesCodec.decode(key, it) }

    internal fun write(key: String, capabilities: InstanceCapabilities) {
        files.write(fileOf(key), TvCapabilitiesCodec.encode(key, capabilities))
    }

    fun deleteAll() = files.deleteAll()

    private fun fileOf(key: String) = "capabilities-$key.json"
}

/** What asking the server again says about capabilities the app already opened with. */
internal sealed interface TvCapabilitiesRefresh {
    data object Unchanged : TvCapabilitiesRefresh
    data class Changed(val capabilities: InstanceCapabilities) : TvCapabilitiesRefresh
    data object Expired : TvCapabilitiesRefresh
    data object Unreachable : TvCapabilitiesRefresh
}

/** [ask] returns null when the server no longer accepts the device. */
internal suspend fun refreshCapabilities(
    current: InstanceCapabilities,
    ask: suspend () -> InstanceCapabilities?,
): TvCapabilitiesRefresh = try {
    when (val fresh = ask()) {
        null -> TvCapabilitiesRefresh.Expired
        current -> TvCapabilitiesRefresh.Unchanged
        else -> TvCapabilitiesRefresh.Changed(fresh)
    }
} catch (cancel: CancellationException) {
    throw cancel
} catch (_: IOException) {
    TvCapabilitiesRefresh.Unreachable
} catch (_: JSONException) {
    TvCapabilitiesRefresh.Unreachable // Something else answered, such as a proxy's error page.
}
