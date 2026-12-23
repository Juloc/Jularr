package de.juloc.jularr.phone.player

import android.net.Uri
import androidx.annotation.OptIn
import androidx.media3.common.C
import androidx.media3.common.PlaybackParameters
import androidx.media3.common.util.UnstableApi
import de.juloc.jularr.core.player.JularrMedia3Player
import de.juloc.jularr.core.player.JularrPlaybackMetadata
import de.juloc.jularr.phone.session.CurrentAccount

/** What Media3 is given: the session's stream with the account's token. Subtitles are drawn by the app, not by Media3. */
@OptIn(UnstableApi::class)
internal class PlayerStream(
    private val player: JularrMedia3Player,
    private val account: CurrentAccount,
    private val onSignedOut: () -> Unit,
) {
    /** Null while no session is open. */
    var url: String? = null

    fun open(state: PlayerState, positionMs: Long, run: Boolean) {
        val stream = url ?: return
        val token = account.tokens.current ?: return onSignedOut()
        val asset = state.neighbours.current
        player.open(
            uri = Uri.parse(stream),
            startPositionMs = positionMs,
            playWhenReady = run,
            requestHeaders = mapOf("Authorization" to "Bearer $token"),
            metadata = JularrPlaybackMetadata(
                state.assetId.toString(), asset?.unitTitle ?: asset?.canonicalTitle.orEmpty(), asset?.canonicalTitle,
            ),
        )
    }

    /** The server may renew the token with any answer; the stream requests need the new one. */
    fun refreshToken() {
        account.tokens.current?.let { player.updateRequestHeaders(mapOf("Authorization" to "Bearer $it")) }
    }

    /** The profile's speed and sound language. */
    fun applyPreferences(state: PlayerState) {
        val preferences = state.preferences ?: return
        if (state.speedApplied) return
        state.speedApplied = true
        val speed = preferences.speed.toFloat()
        if (speed in PlayerController.SPEEDS) player.player.playbackParameters = PlaybackParameters(speed)
        val tracks = player.player.trackSelectionParameters.buildUpon().clearOverridesOfType(C.TRACK_TYPE_AUDIO)
        preferences.audioLanguage?.takeIf { it.isNotBlank() }?.let { tracks.setPreferredAudioLanguage(it) }
        player.player.trackSelectionParameters = tracks.build()
    }

    /** Before another file: nothing of this one stays. */
    fun clear() {
        url = null
    }
}
