package de.juloc.jularr.phone.player

import android.content.Context

/** What to play: one stored file, and the title it belongs to where the caller knows it. The server knows where to continue. */
internal data class PlayRequest(val assetId: Long, val workId: Long? = null)

/** The only way from a page into the player. */
internal object PlayerLauncher {
    fun play(context: Context, request: PlayRequest) {
        // The player is the next step (docs/plans/mobile-app.md); until then a tap does nothing.
    }
}
