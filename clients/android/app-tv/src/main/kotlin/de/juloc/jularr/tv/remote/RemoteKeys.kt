package de.juloc.jularr.tv.remote

import android.os.SystemClock
import android.view.InputDevice
import android.view.KeyCharacterMap
import android.view.KeyEvent
import android.view.View
import androidx.activity.ComponentActivity
import androidx.core.view.ViewCompat
import androidx.core.view.WindowCompat
import androidx.core.view.WindowInsetsCompat

/** How long the screen stays on after the last command: about what a press on the real remote gives. */
private const val AWAKE_MS = 5 * 60_000L

/** Presses keys in the activity's own window, so every page behaves as with the TV's remote. Main thread only. */
internal class RemoteKeys(private val activity: ComponentActivity, private val onHome: () -> Unit) : RemoteTv {
    private val window get() = activity.window.decorView
    private val sleepAgain = Runnable { window.keepScreenOn = false }

    override fun steered() {
        window.keepScreenOn = true
        window.removeCallbacks(sleepAgain)
        window.postDelayed(sleepAgain, AWAKE_MS)
    }

    override fun press(keyCode: Int) {
        wake()
        val now = SystemClock.uptimeMillis()
        for (action in intArrayOf(KeyEvent.ACTION_DOWN, KeyEvent.ACTION_UP)) {
            window.dispatchKeyEvent(
                KeyEvent(
                    now, now, action, keyCode, 0, 0, KeyCharacterMap.VIRTUAL_KEYBOARD, 0,
                    KeyEvent.FLAG_FROM_SYSTEM, InputDevice.SOURCE_DPAD,
                ),
            )
        }
    }

    override fun back() {
        wake()
        if (ViewCompat.getRootWindowInsets(window)?.isVisible(WindowInsetsCompat.Type.ime()) == true) {
            WindowCompat.getInsetsController(activity.window, window).hide(WindowInsetsCompat.Type.ime())
        } else if (activity.onBackPressedDispatcher.hasEnabledCallbacks()) {
            // Without a page to go back to, BACK would close the app.
            activity.onBackPressedDispatcher.onBackPressed()
        }
    }

    override fun home() {
        wake()
        onHome()
    }

    /** After a mouse or a touch the window takes no keys until something has the focus again. */
    private fun wake() {
        if (window.isInTouchMode) window.requestFocusFromTouch()
        if (window.findFocus() == null) window.findViewById<View>(android.R.id.content)?.requestFocus()
    }
}
