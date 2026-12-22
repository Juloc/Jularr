package de.juloc.jularr.core.app.server

import android.content.Context

/** The server the app is connected to. */
interface ServerOriginStore {
    var origin: String?
}

class ServerSettings(context: Context) : ServerOriginStore {
    private val preferences = context.getSharedPreferences("jularr_mobile_server", Context.MODE_PRIVATE)

    override var origin: String?
        get() = preferences.getString(KEY_ORIGIN, null)?.takeIf { it.isNotBlank() }
        set(value) {
            preferences.edit().apply {
                if (value.isNullOrBlank()) remove(KEY_ORIGIN) else putString(KEY_ORIGIN, ServerOrigin.normalize(value))
            }.apply()
        }

    private companion object {
        const val KEY_ORIGIN = "server_origin"
    }
}
