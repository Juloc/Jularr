package de.juloc.jularr.tv

import android.content.Context
import de.juloc.jularr.core.update.SemVer

/** The small hint on the home screen that leads to the update screen. */
sealed interface TvUpdateHint {
    /** The server needs a newer app than this one. */
    data class Required(val minimumVersion: String) : TvUpdateHint

    /** GitHub has a newer app; the update screen downloads, checks and installs it. */
    data class Available(val version: String) : TvUpdateHint
}

internal object TvUpdateHints {
    /**
     * The hint to show, if any. A development build (`-dev`) never shows one. "Required" wins: an older app may not show everything the
     * server sends.
     */
    fun choose(current: String, minimum: String?, available: String?): TvUpdateHint? {
        if (current.endsWith("-dev")) return null
        val installed = SemVer.parse(current) ?: return null
        if (minimum != null && SemVer.parse(minimum)?.let { installed < it } == true) return TvUpdateHint.Required(minimum)
        if (available != null && SemVer.parse(available)?.let { installed < it } == true) return TvUpdateHint.Available(available)
        return null
    }
}

/** The newest version GitHub offered, kept so the hint shows again on the next start without asking GitHub again that day. */
internal class TvUpdateHintStore(context: Context) {
    private val preferences = context.applicationContext.getSharedPreferences("jularr_tv_update_hint", Context.MODE_PRIVATE)

    var lastAvailableVersion: String?
        get() = preferences.getString("last_available_version", null)
        set(value) {
            preferences.edit().putString("last_available_version", value).apply()
        }
}
