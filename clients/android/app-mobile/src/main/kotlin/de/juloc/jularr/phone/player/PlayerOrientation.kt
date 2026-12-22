package de.juloc.jularr.phone.player

import android.app.Activity
import android.content.pm.ActivityInfo
import android.provider.Settings
import android.view.OrientationEventListener

/**
 * The rotate button forces landscape or portrait. Once the phone is held that way, its own rotation rule holds again (when
 * automatic rotation is on).
 */
internal class PlayerOrientation(private val activity: Activity) : OrientationEventListener(activity) {
    var forcedLandscape = false
        private set
    private var forced = false

    fun force(landscape: Boolean) {
        forced = true
        forcedLandscape = landscape
        activity.requestedOrientation =
            if (landscape) ActivityInfo.SCREEN_ORIENTATION_SENSOR_LANDSCAPE else ActivityInfo.SCREEN_ORIENTATION_PORTRAIT
        enable()
    }

    override fun onOrientationChanged(degrees: Int) {
        if (!forced || degrees == ORIENTATION_UNKNOWN) return
        val held = when (degrees) {
            in 75..105, in 255..285 -> true
            in 0..15, in 345..359 -> false
            else -> return
        }
        val automatic = Settings.System.getInt(activity.contentResolver, Settings.System.ACCELEROMETER_ROTATION, 0) == 1
        if (held == forcedLandscape && automatic) {
            forced = false
            forcedLandscape = false
            activity.requestedOrientation = ActivityInfo.SCREEN_ORIENTATION_UNSPECIFIED
            disable()
        }
    }
}
