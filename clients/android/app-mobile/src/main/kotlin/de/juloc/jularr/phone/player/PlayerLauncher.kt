package de.juloc.jularr.phone.player

import android.app.Activity
import android.content.Context
import android.content.Intent

/** What to play: one stored file, and the title it belongs to where the caller knows it. The server knows where to continue. */
internal data class PlayRequest(val assetId: Long, val workId: Long? = null)

/** The only way from a page into the player. A second request replaces the running title. */
internal object PlayerLauncher {
    private const val EXTRA_ASSET = "asset"

    fun play(context: Context, request: PlayRequest) {
        val intent = Intent(context, PlayerActivity::class.java).putExtra(EXTRA_ASSET, request.assetId)
        if (context !is Activity) intent.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
        context.startActivity(intent)
    }

    fun requestOf(intent: Intent): PlayRequest? = intent.getLongExtra(EXTRA_ASSET, 0L).takeIf { it > 0 }?.let { PlayRequest(it) }
}
