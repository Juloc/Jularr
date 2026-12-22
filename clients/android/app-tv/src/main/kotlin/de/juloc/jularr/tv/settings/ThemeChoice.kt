package de.juloc.jularr.tv.settings

import android.content.Context
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue

/** How this TV wants to look. Only stored so far: the other screens read it in a later step. */
internal data class Theme(val light: Boolean = false, val accent: String = Accents.first(), val reducedMotion: Boolean = false)

/** The six accent colours the Appearance section offers, the default first. */
internal val Accents = listOf("#f1f1f4", "#4c8dff", "#8b7bff", "#22c3b4", "#ff6b9a", "#ffc24b")

/** The one store of the theme choice, per TV. */
internal object ThemeChoice {
    private const val PREFERENCES = "jularr_tv_theme"
    private const val KEY_LIGHT = "light"
    private const val KEY_ACCENT = "accent"
    private const val KEY_MOTION = "reduced_motion"

    var theme by mutableStateOf(Theme())
        private set

    fun restore(context: Context): Theme {
        val stored = context.getSharedPreferences(PREFERENCES, Context.MODE_PRIVATE)
        theme = themeOf(stored.getBoolean(KEY_LIGHT, false), stored.getString(KEY_ACCENT, null), stored.getBoolean(KEY_MOTION, false))
        return theme
    }

    fun save(context: Context, next: Theme) {
        theme = next
        context.getSharedPreferences(PREFERENCES, Context.MODE_PRIVATE).edit()
            .putBoolean(KEY_LIGHT, next.light).putString(KEY_ACCENT, next.accent).putBoolean(KEY_MOTION, next.reducedMotion).apply()
    }
}

/** A stored value the app does not know (an older or newer palette) falls back to the default accent. */
internal fun themeOf(light: Boolean, accent: String?, reducedMotion: Boolean): Theme =
    Theme(light, accent?.takeIf { it in Accents } ?: Accents.first(), reducedMotion)
