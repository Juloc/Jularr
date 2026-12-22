package de.juloc.jularr.phone.ui

import android.content.Context
import android.provider.Settings
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue

/** The seconds a double tap can jump. */
internal val DoubleTapChoices = listOf(5, 10, 15, 30)

private const val DEFAULT_DOUBLE_TAP = 10

/** The settings that belong to this phone and not to the profile: read when a window starts, then only from memory. */
internal object PhoneSettings {
    private const val PREFERENCES = "jularr_mobile_phone"
    private const val KEY_DOUBLE_TAP = "double_tap_seconds"
    private const val KEY_SWIPE = "swipe_levels"
    private const val KEY_PIP = "pip_on_leave"
    private const val KEY_MOTION = "less_motion"

    var doubleTapSeconds by mutableStateOf(DEFAULT_DOUBLE_TAP)
        private set
    /** Swiping up and down on the video changes brightness and volume. */
    var swipeLevels by mutableStateOf(true)
        private set
    var pipOnLeave by mutableStateOf(true)
        private set
    /** Nothing slides; until the viewer chooses, the system's animation setting decides. */
    var lessMotion by mutableStateOf(false)
        private set

    val skipMs: Long get() = doubleTapSeconds * 1000L

    fun restore(context: Context) {
        val stored = context.getSharedPreferences(PREFERENCES, Context.MODE_PRIVATE)
        doubleTapSeconds = doubleTapOf(stored.getInt(KEY_DOUBLE_TAP, DEFAULT_DOUBLE_TAP))
        swipeLevels = stored.getBoolean(KEY_SWIPE, true)
        pipOnLeave = stored.getBoolean(KEY_PIP, true)
        lessMotion = if (stored.contains(KEY_MOTION)) {
            stored.getBoolean(KEY_MOTION, false)
        } else {
            Settings.Global.getFloat(context.contentResolver, Settings.Global.ANIMATOR_DURATION_SCALE, 1f) == 0f
        }
    }

    fun chooseDoubleTap(context: Context, seconds: Int) {
        doubleTapSeconds = doubleTapOf(seconds)
        edit(context).putInt(KEY_DOUBLE_TAP, doubleTapSeconds).apply()
    }

    fun chooseSwipeLevels(context: Context, on: Boolean) {
        swipeLevels = on
        edit(context).putBoolean(KEY_SWIPE, on).apply()
    }

    fun choosePipOnLeave(context: Context, on: Boolean) {
        pipOnLeave = on
        edit(context).putBoolean(KEY_PIP, on).apply()
    }

    fun chooseLessMotion(context: Context, on: Boolean) {
        lessMotion = on
        edit(context).putBoolean(KEY_MOTION, on).apply()
    }

    private fun edit(context: Context) = context.getSharedPreferences(PREFERENCES, Context.MODE_PRIVATE).edit()
}

/** A stored value that is not offered falls back to the default. */
internal fun doubleTapOf(seconds: Int): Int = seconds.takeIf { it in DoubleTapChoices } ?: DEFAULT_DOUBLE_TAP
