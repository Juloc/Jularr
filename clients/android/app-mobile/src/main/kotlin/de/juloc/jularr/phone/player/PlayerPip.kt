package de.juloc.jularr.phone.player

import android.app.PendingIntent
import android.app.PictureInPictureParams
import android.app.RemoteAction
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.content.pm.PackageManager
import android.graphics.drawable.Icon
import android.os.Build
import android.util.Rational
import androidx.activity.ComponentActivity
import androidx.core.content.ContextCompat
import de.juloc.jularr.R
import de.juloc.jularr.core.app.texts.TextFormat
import de.juloc.jularr.core.app.texts.Texts
import de.juloc.jularr.phone.ui.PhoneSettings

internal enum class PipAction { BACK, PLAY_PAUSE, FORWARD }

/** Picture in picture: the shape of the video, play/pause and a skip back and forward. */
internal class PlayerPip(private val activity: ComponentActivity, private val onAction: (PipAction) -> Unit) {
    private val supported = activity.packageManager.hasSystemFeature(PackageManager.FEATURE_PICTURE_IN_PICTURE)
    private var params: PictureInPictureParams? = null

    private val receiver = object : BroadcastReceiver() {
        override fun onReceive(context: Context, intent: Intent) {
            PipAction.entries.getOrNull(intent.getIntExtra(EXTRA, -1))?.let(onAction)
        }
    }

    fun register() =
        ContextCompat.registerReceiver(activity, receiver, IntentFilter(ACTION), ContextCompat.RECEIVER_NOT_EXPORTED)

    fun unregister() = activity.unregisterReceiver(receiver)

    /** [playing] also decides whether leaving the app shrinks the video by itself (Android 12 and later). */
    fun update(playing: Boolean, ratio: Float) {
        if (!supported) return
        // Android accepts shapes between 1:2.39 and 2.39:1.
        val shape = Rational((ratio.coerceIn(0.42f, 2.39f) * 1000).toInt(), 1000)
        val play = if (playing) R.drawable.ic_pip_pause else R.drawable.ic_pip_play
        val next = PictureInPictureParams.Builder()
            .setAspectRatio(shape)
            .setActions(
                listOf(
                    action(PipAction.BACK, R.drawable.ic_pip_back, R.string.mobile_player_rewind),
                    action(PipAction.PLAY_PAUSE, play, if (playing) R.string.mobile_player_pause else R.string.mobile_player_play),
                    action(PipAction.FORWARD, R.drawable.ic_pip_forward, R.string.mobile_player_forward),
                ),
            )
        if (Build.VERSION.SDK_INT >= 31) next.setAutoEnterEnabled(playing && PhoneSettings.pipOnLeave)
        params = next.build().also(activity::setPictureInPictureParams)
    }

    fun enter() {
        val ready = params ?: return
        activity.enterPictureInPictureMode(ready)
    }

    private fun action(kind: PipAction, icon: Int, label: Int): RemoteAction {
        val intent = Intent(ACTION).setPackage(activity.packageName).putExtra(EXTRA, kind.ordinal)
        val pending = PendingIntent.getBroadcast(
            activity, kind.ordinal, intent, PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT,
        )
        val set = Texts.current.value
        // Only the skip labels have a number; the others ignore it.
        val args = arrayOf<Any>(if (kind == PipAction.FORWARD) PhoneSettings.jump.forward else PhoneSettings.jump.back)
        val server = set.texts[TextFormat.keyOf(activity.resources.getResourceEntryName(label))]
        val text = server?.let { TextFormat.format(it, activity.resources.getString(label), args, set.locale) }
            ?: activity.getString(label, *args)
        return RemoteAction(Icon.createWithResource(activity, icon), text, text, pending)
    }

    private companion object {
        const val ACTION = "de.juloc.jularr.player.PIP"
        const val EXTRA = "action"
    }
}
