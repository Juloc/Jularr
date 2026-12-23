package de.juloc.jularr.phone.player

import android.content.Intent
import android.content.res.Configuration
import android.graphics.Color
import android.os.Build
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.SystemBarStyle
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.viewModels
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.runtime.snapshotFlow
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.lifecycleScope
import de.juloc.jularr.MainActivity
import de.juloc.jularr.core.app.texts.Texts
import de.juloc.jularr.phone.ui.ArtworkServer
import de.juloc.jularr.phone.ui.LocalArtworkServer
import de.juloc.jularr.phone.ui.PhoneSettings
import de.juloc.jularr.phone.ui.PhoneTheme
import de.juloc.jularr.phone.ui.ThemeChoice
import de.juloc.jularr.phone.ui.isLightLook
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.launch

/** The player's window: its place among the app's screens, picture in picture and what happens when it is left. */
class PlayerActivity : ComponentActivity() {
    private val model: PlayerViewModel by viewModels()
    private lateinit var windowControls: PlayerWindow
    private lateinit var orientation: PlayerOrientation
    private lateinit var pip: PlayerPip
    private var inPip by mutableStateOf(false)
    private var registered = false

    override fun onCreate(savedInstanceState: Bundle?) {
        ThemeChoice.restore(this)
        Texts.restore(this)
        PhoneSettings.restore(this)
        super.onCreate(savedInstanceState)
        fadeOnly()
        val account = PlayerAccount.current.value
        // The process was ended: the app starts again and signs in.
        if (account == null) return backToApp()
        windowControls = PlayerWindow(this).also { it.prepare() }
        orientation = PlayerOrientation(this)
        pip = PlayerPip(this, ::onPip)
        pip.register()
        registered = true
        // After a rotation the running title stays; the intent may name an earlier one.
        if (model.controller == null) {
            val request = PlayerLauncher.requestOf(intent) ?: return finish()
            model.play(account, request)
        }
        lifecycleScope.launch {
            PlayerAccount.current.collectLatest {
                if (it == null || it.accountKey != model.controller?.account?.accountKey) close()
            }
        }
        setContent {
            val light = isLightLook(ThemeChoice.look)
            LaunchedEffect(light) {
                val bottom = if (light) SystemBarStyle.light(Color.TRANSPARENT, Color.TRANSPARENT) else SystemBarStyle.dark(Color.TRANSPARENT)
                enableEdgeToEdge(SystemBarStyle.dark(Color.TRANSPARENT), bottom)
            }
            val controller = model.controller ?: return@setContent
            LaunchedEffect(Unit) {
                snapshotFlow { model.ending }.collect { end ->
                    if (end == PlayerEnd.FINISHED) close() else if (end == PlayerEnd.SIGNED_OUT) backToApp()
                }
            }
            LaunchedEffect(controller) {
                // The settings are read too: the small window's labels and its opening by itself follow them.
                snapshotFlow {
                    Triple(controller.state.playing, controller.state.videoRatio, PhoneSettings.jump to PhoneSettings.pipOnLeave)
                }.collect { (playing, ratio, _) ->
                    pip.update(playing, ratio)
                    window.decorView.keepScreenOn = playing
                }
            }
            val server = remember(controller) { ArtworkServer(controller.account.origin) { controller.account.tokens.current } }
            CompositionLocalProvider(LocalArtworkServer provides server) {
                PhoneTheme {
                    PlayerScreen(model, controller, windowControls, inPip, PlayerHost(::close, pip::enter, orientation))
                }
            }
        }
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        setIntent(intent)
        val account = PlayerAccount.current.value ?: return
        PlayerLauncher.requestOf(intent)?.let { model.play(account, it) }
    }

    override fun onStart() {
        super.onStart()
        model.controller?.setForeground(true)
    }

    override fun onStop() {
        if (!isChangingConfigurations) model.controller?.setForeground(false)
        super.onStop()
    }

    override fun onPause() {
        // Released here and not later: the next player may start before this screen is destroyed.
        if (isFinishing) model.release()
        super.onPause()
    }

    override fun onDestroy() {
        if (registered) {
            pip.unregister()
            orientation.disable()
        }
        super.onDestroy()
    }

    override fun onUserLeaveHint() {
        super.onUserLeaveHint()
        // Android 12 and later enter by themselves.
        if (Build.VERSION.SDK_INT < 31 && PhoneSettings.pipOnLeave && model.controller?.state?.playing == true) pip.enter()
    }

    override fun onPictureInPictureModeChanged(isInPictureInPictureMode: Boolean, newConfig: Configuration) {
        super.onPictureInPictureModeChanged(isInPictureInPictureMode, newConfig)
        inPip = isInPictureInPictureMode
        if (isInPictureInPictureMode) model.screen.open(null)
        // Left the small window while stopped: it was closed.
        else if (lifecycle.currentState == Lifecycle.State.CREATED) close()
    }

    private fun onPip(action: PipAction) {
        val controller = model.controller ?: return
        when (action) {
            PipAction.BACK -> controller.seekBy(-PhoneSettings.backMs)
            PipAction.PLAY_PAUSE -> controller.togglePlayback()
            PipAction.FORWARD -> controller.seekBy(PhoneSettings.forwardMs)
        }
    }

    override fun finish() {
        super.finish()
        fadeOnly()
    }

    /** With less motion this window comes and goes with a short fade instead of the system's slide or zoom. */
    @Suppress("DEPRECATION")
    private fun fadeOnly() {
        if (PhoneSettings.lessMotion) overridePendingTransition(android.R.anim.fade_in, android.R.anim.fade_out)
    }

    private fun close() {
        model.release()
        finish()
    }

    private fun backToApp() {
        startActivity(Intent(this, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
        model.release()
        finish()
    }
}
