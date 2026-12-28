package de.juloc.jularr.phone.ui

import android.content.Context
import android.content.SharedPreferences
import android.net.ConnectivityManager
import android.provider.Settings
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import de.juloc.jularr.core.app.player.JumpSeconds
import de.juloc.jularr.core.app.player.QualityByNetwork

/** The settings that belong to this phone and not to the profile: read when a window starts, then only from memory. */
internal object PhoneSettings {
    private const val PREFERENCES = "jularr_mobile_phone"
    /** The one number of earlier versions, read once. */
    private const val KEY_OLD_JUMP = "double_tap_seconds"
    private const val KEY_JUMP_BACK = "jump_back_seconds"
    private const val KEY_JUMP_FORWARD = "jump_forward_seconds"
    private const val KEY_QUALITY_WIFI = "quality_wifi"
    private const val KEY_QUALITY_MOBILE = "quality_mobile"
    private const val KEY_SWIPE = "swipe_levels"
    private const val KEY_PIP = "pip_on_leave"
    private const val KEY_MOTION = "less_motion"

    /** How far a double tap and the round buttons jump. */
    var jump by mutableStateOf(JumpSeconds(JumpSeconds.BACK, JumpSeconds.FORWARD))
        private set
    /** The viewer's default picture quality; null until one is chosen, then the server decides. */
    var wifiQuality by mutableStateOf<Int?>(null)
        private set
    var mobileQuality by mutableStateOf<Int?>(null)
        private set
    /** Swiping up and down on the video changes brightness and volume. */
    var swipeLevels by mutableStateOf(true)
        private set
    var pipOnLeave by mutableStateOf(true)
        private set
    /** Nothing slides; until the viewer chooses, the system's animation setting decides. */
    var lessMotion by mutableStateOf(false)
        private set

    val backMs: Long get() = jump.back * 1000L
    val forwardMs: Long get() = jump.forward * 1000L

    /** The step of one jump to [side]: -1 back, 1 forward. */
    fun jumpMs(side: Int): Long = if (side < 0) backMs else forwardMs

    fun restore(context: Context) {
        val stored = context.getSharedPreferences(PREFERENCES, Context.MODE_PRIVATE)
        restoreJump(stored)
        wifiQuality = stored.getInt(KEY_QUALITY_WIFI, 0).takeIf { it > 0 }
        mobileQuality = stored.getInt(KEY_QUALITY_MOBILE, 0).takeIf { it > 0 }
        swipeLevels = stored.getBoolean(KEY_SWIPE, true)
        pipOnLeave = stored.getBoolean(KEY_PIP, true)
        lessMotion = if (stored.contains(KEY_MOTION)) {
            stored.getBoolean(KEY_MOTION, false)
        } else {
            Settings.Global.getFloat(context.contentResolver, Settings.Global.ANIMATOR_DURATION_SCALE, 1f) == 0f
        }
    }

    fun chooseJump(context: Context, seconds: JumpSeconds) {
        jump = seconds
        edit(context).putInt(KEY_JUMP_BACK, seconds.back).putInt(KEY_JUMP_FORWARD, seconds.forward).apply()
    }

    private fun restoreJump(stored: SharedPreferences) {
        fun read(key: String) = if (stored.contains(key)) stored.getInt(key, 0) else null
        val old = read(KEY_OLD_JUMP)
        jump = JumpSeconds.of(read(KEY_JUMP_BACK), read(KEY_JUMP_FORWARD), old)
        if (old != null) {
            stored.edit().remove(KEY_OLD_JUMP).putInt(KEY_JUMP_BACK, jump.back).putInt(KEY_JUMP_FORWARD, jump.forward).apply()
        }
    }

    fun chooseWifiQuality(context: Context, quality: Int) {
        wifiQuality = quality
        edit(context).putInt(KEY_QUALITY_WIFI, quality).apply()
    }

    fun chooseMobileQuality(context: Context, quality: Int) {
        mobileQuality = quality
        edit(context).putInt(KEY_QUALITY_MOBILE, quality).apply()
    }

    /** What a video starts with on the network the phone is on now; null leaves it to the server. */
    fun startQuality(context: Context): Int? {
        val network = context.getSystemService(ConnectivityManager::class.java)
        return QualityByNetwork.pick(network?.isActiveNetworkMetered == true, wifiQuality, mobileQuality)?.takeIf { it > 1 }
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
