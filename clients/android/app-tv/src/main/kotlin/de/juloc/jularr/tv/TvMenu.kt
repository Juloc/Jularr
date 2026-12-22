package de.juloc.jularr.tv

import android.content.Context
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import de.juloc.jularr.core.api.catalog.TvMenuEntryV1
import org.json.JSONArray
import org.json.JSONObject

/**
 * The TV's side menu comes from the server (`/api/v1/tv/menu`), so an entry hidden there leaves the TV with no app update. The last menu is
 * kept, so the TV starts with the right entries and nothing jumps. An old server or none: the app's own menu.
 */
object TvMenu {
    private const val PREFERENCES = "jularr_tv_menu"
    private const val KEY_MENU = "menu_v1"

    var layout by mutableStateOf(TvMenuLayout.choose(null))
        private set

    fun restore(context: Context) {
        val stored = context.getSharedPreferences(PREFERENCES, Context.MODE_PRIVATE).getString(KEY_MENU, null) ?: return
        layout = TvMenuLayout.choose(runCatching { TvMenuLayout.parse(JSONArray(stored)) }.getOrNull())
    }

    /** null means the server is older and sends no menu: back to the app's own. */
    fun replace(context: Context, entries: List<TvMenuEntryV1>?) {
        layout = TvMenuLayout.choose(entries)
        val preferences = context.getSharedPreferences(PREFERENCES, Context.MODE_PRIVATE).edit()
        if (entries == null) preferences.remove(KEY_MENU)
        else preferences.putString(KEY_MENU, JSONArray(entries.map { JSONObject().put("kind", it.kind).put("place", it.place) }).toString())
        preferences.apply()
    }
}

data class TvMenuLayoutV1(val main: List<TvRoute>, val footer: List<TvRoute>)

/** Pure menu rules, kept apart from Android so unit tests can check them. */
object TvMenuLayout {
    private val defaults = TvMenuLayoutV1(
        main = listOf(TvRoute.Search, TvRoute.Home, TvRoute.Library, TvRoute.Watchlist),
        footer = listOf(TvRoute.ProfileSelect, TvRoute.Settings),
    )

    private fun routeOf(kind: String): TvRoute? = when (kind) {
        "search" -> TvRoute.Search
        "home" -> TvRoute.Home
        "library" -> TvRoute.Library
        "watchlist" -> TvRoute.Watchlist
        "profiles" -> TvRoute.ProfileSelect
        "settings" -> TvRoute.Settings
        else -> null
    }

    fun parse(json: JSONArray): List<TvMenuEntryV1> =
        (0 until json.length()).map { json.getJSONObject(it) }.map { TvMenuEntryV1(it.getString("kind"), it.getString("place")) }

    /**
     * The server's entries in its order. Unknown kinds and places are skipped, each entry shows once, and home and settings are always
     * there, so a server can never lock the TV out of its start page or its settings.
     */
    fun choose(entries: List<TvMenuEntryV1>?): TvMenuLayoutV1 {
        if (entries == null) return defaults
        val seen = mutableSetOf<TvRoute>()
        val main = mutableListOf<TvRoute>()
        val footer = mutableListOf<TvRoute>()
        for (entry in entries) {
            val route = routeOf(entry.kind) ?: continue
            val list = when (entry.place) {
                "main" -> main
                "footer" -> footer
                else -> continue
            }
            if (seen.add(route)) list += route
        }
        // Servers name no Library entry yet: it stands before Favorites, which needs the same rights.
        if (TvRoute.Library !in seen && TvRoute.Watchlist in main) main.add(main.indexOf(TvRoute.Watchlist), TvRoute.Library)
        if (TvRoute.Home !in seen) main += TvRoute.Home
        if (TvRoute.Settings !in seen) footer += TvRoute.Settings
        return TvMenuLayoutV1(main, footer)
    }
}
