package de.juloc.jularr.tv

import android.content.Context
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue

/**
 * The TV's accent comes from the server (`/api/v1/tv/look`, the profile's accent chosen on the web), so a new colour shows on the TV
 * with no app update. The last one is kept, so the TV starts in the right colour. An old server, none, or a value the app cannot read:
 * the built-in accent.
 */
object TvLook {
    private const val PREFERENCES = "jularr_tv_look"
    private const val KEY_ACCENT = "accent_v1"

    /** The accent as ARGB, or null for the built-in one. */
    var accent by mutableStateOf<Long?>(null)
        private set

    fun restore(context: Context) {
        accent = TvLookFormat.argbOf(context.getSharedPreferences(PREFERENCES, Context.MODE_PRIVATE).getString(KEY_ACCENT, null))
    }

    fun replace(context: Context, accentHex: String?) {
        accent = TvLookFormat.argbOf(accentHex)
        val preferences = context.getSharedPreferences(PREFERENCES, Context.MODE_PRIVATE).edit()
        if (accent == null) preferences.remove(KEY_ACCENT) else preferences.putString(KEY_ACCENT, accentHex)
        preferences.apply()
    }
}

/** Pure colour rules, kept apart from Android so unit tests can check them. */
object TvLookFormat {
    private val hex = Regex("^#[0-9a-fA-F]{6}$")

    /** `#rrggbb` as an opaque ARGB value; null for anything else. */
    fun argbOf(accentHex: String?): Long? =
        accentHex?.takeIf { hex.matches(it) }?.substring(1)?.toLong(16)?.or(0xFF000000L)
}
