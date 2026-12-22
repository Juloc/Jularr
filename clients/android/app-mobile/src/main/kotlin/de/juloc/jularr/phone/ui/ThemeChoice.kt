package de.juloc.jularr.phone.ui

import android.content.Context
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue

internal enum class ThemeMode { DARK, LIGHT, PHONE }

/** How this phone wants the app to look. */
internal data class Look(val mode: ThemeMode = ThemeMode.DARK, val accent: String = Accents.first())

/** The one store of the look, per phone. */
internal object ThemeChoice {
    private const val PREFERENCES = "jularr_mobile_theme"
    private const val KEY_MODE = "mode"
    private const val KEY_ACCENT = "accent"

    var look by mutableStateOf(Look())
        private set

    fun restore(context: Context) {
        val stored = context.getSharedPreferences(PREFERENCES, Context.MODE_PRIVATE)
        look = lookOf(stored.getString(KEY_MODE, null), stored.getString(KEY_ACCENT, null))
    }

    fun save(context: Context, next: Look) {
        look = next
        context.getSharedPreferences(PREFERENCES, Context.MODE_PRIVATE).edit()
            .putString(KEY_MODE, next.mode.name).putString(KEY_ACCENT, next.accent).apply()
    }
}

/** A stored value the app does not know falls back to the default. */
internal fun lookOf(mode: String?, accent: String?): Look = Look(
    ThemeMode.entries.firstOrNull { it.name == mode } ?: ThemeMode.DARK,
    accent?.takeIf { it in Accents } ?: Accents.first(),
)
