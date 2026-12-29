package de.juloc.jularr

import android.content.ActivityNotFoundException
import android.content.Intent
import android.graphics.Color
import android.net.Uri
import android.os.Bundle
import android.view.View
import android.view.ViewTreeObserver
import androidx.activity.ComponentActivity
import androidx.activity.SystemBarStyle
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.viewModels
import androidx.compose.runtime.SideEffect
import de.juloc.jularr.phone.AppViewModel
import de.juloc.jularr.phone.PhoneApp
import de.juloc.jularr.phone.Stage
import de.juloc.jularr.phone.ui.PhoneSettings
import de.juloc.jularr.phone.ui.PhoneTheme
import de.juloc.jularr.phone.ui.StatusPicture
import de.juloc.jularr.phone.ui.ThemeChoice
import de.juloc.jularr.phone.ui.isLightLook
import de.juloc.jularr.phone.ui.lightStatusIcons

/** The phone app's window; what it shows is in [PhoneApp]. */
class MainActivity : ComponentActivity() {
    private val model: AppViewModel by viewModels()

    override fun onCreate(savedInstanceState: Bundle?) {
        ThemeChoice.restore(this)
        PhoneSettings.restore(this)
        super.onCreate(savedInstanceState)
        setContent {
            val light = isLightLook(ThemeChoice.look)
            val pictured = StatusPicture.shown
            SideEffect {
                enableEdgeToEdge(barStyle(lightStatusIcons(light, pictured)), barStyle(!light))
            }
            PhoneTheme { PhoneApp(model, ::openBrowser) }
        }
        holdSplashWhileStarting()
    }

    /** Nothing is drawn, so the splash stays, until the first page is known: no empty page in between. */
    private fun holdSplashWhileStarting() {
        val content = findViewById<View>(android.R.id.content)
        content.viewTreeObserver.addOnPreDrawListener(object : ViewTreeObserver.OnPreDrawListener {
            override fun onPreDraw(): Boolean {
                if (model.stage == Stage.Starting) return false
                content.viewTreeObserver.removeOnPreDrawListener(this)
                return true
            }
        })
    }

    /** "dark" means a dark bar, so white icons on it. */
    private fun barStyle(lightIcons: Boolean): SystemBarStyle =
        if (lightIcons) SystemBarStyle.dark(Color.TRANSPARENT) else SystemBarStyle.light(Color.TRANSPARENT, Color.TRANSPARENT)

    override fun onResume() {
        super.onResume()
        model.onResume()
    }

    /** The website's pairing page, with the code filled in. The code is public; the pairing id never leaves the app. */
    private fun openBrowser(origin: String, code: String) {
        try {
            startActivity(Intent(Intent.ACTION_VIEW, Uri.parse("$origin/settings/devices?code=$code")))
        } catch (_: ActivityNotFoundException) {
            // Without a browser the code on the screen still works at a computer.
        }
    }
}
