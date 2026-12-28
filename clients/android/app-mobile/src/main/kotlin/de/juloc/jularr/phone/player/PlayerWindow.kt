package de.juloc.jularr.phone.player

import android.app.Activity
import android.content.Context
import android.media.AudioManager
import android.os.Build
import android.provider.Settings
import android.view.WindowManager
import androidx.core.view.WindowCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.WindowInsetsControllerCompat
import de.juloc.jularr.core.app.player.Gestures
import kotlin.math.roundToInt

/** The system bars, the brightness of this window only and the media volume. */
internal class PlayerWindow(private val activity: Activity) {
    private val audio = activity.getSystemService(Context.AUDIO_SERVICE) as AudioManager

    fun prepare() {
        if (Build.VERSION.SDK_INT >= 28) {
            activity.window.attributes = activity.window.attributes.apply {
                layoutInDisplayCutoutMode = WindowManager.LayoutParams.LAYOUT_IN_DISPLAY_CUTOUT_MODE_SHORT_EDGES
            }
        }
    }

    /** Over the whole screen in landscape; a swipe from an edge shows the bars for a moment. */
    fun immersive(hide: Boolean) {
        val controller = WindowCompat.getInsetsController(activity.window, activity.window.decorView)
        controller.systemBarsBehavior = WindowInsetsControllerCompat.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE
        if (hide) controller.hide(WindowInsetsCompat.Type.systemBars()) else controller.show(WindowInsetsCompat.Type.systemBars())
    }

    /** The brightness as the eye sees it, 0 to 1: this window's own, else the phone's. */
    fun brightness(): Float {
        val own = activity.window.attributes.screenBrightness
        val value = if (own >= 0f) own else Settings.System.getInt(activity.contentResolver, Settings.System.SCREEN_BRIGHTNESS, 128) / 255f
        return Gestures.brightnessSeen(value)
    }

    /** Null gives the brightness back to the phone. */
    fun setBrightness(level: Float?) {
        // Zero would switch the screen off on some phones.
        val value = level?.let { Gestures.windowBrightness(it).coerceAtLeast(DARKEST) }
            ?: WindowManager.LayoutParams.BRIGHTNESS_OVERRIDE_NONE
        activity.window.attributes = activity.window.attributes.apply { screenBrightness = value }
    }

    fun volume(): Float = audio.getStreamVolume(AudioManager.STREAM_MUSIC).toFloat() / maxVolume()

    fun setVolume(value: Float) =
        audio.setStreamVolume(AudioManager.STREAM_MUSIC, (value.coerceIn(0f, 1f) * maxVolume()).roundToInt(), 0)

    private fun maxVolume(): Int = audio.getStreamMaxVolume(AudioManager.STREAM_MUSIC).coerceAtLeast(1)

    private companion object {
        const val DARKEST = 0.002f
    }
}
