package de.juloc.jularr.phone.player

import android.net.Uri
import androidx.annotation.OptIn
import androidx.media3.common.C
import androidx.media3.common.MediaItem
import androidx.media3.common.PlaybackParameters
import androidx.media3.common.util.UnstableApi
import de.juloc.jularr.core.api.AppApiException
import de.juloc.jularr.core.player.JularrMedia3Player
import de.juloc.jularr.core.player.JularrPlaybackMetadata
import de.juloc.jularr.phone.session.CurrentAccount
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.launch

/** What Media3 is given: the session's stream with the account's token and the chosen subtitle. */
@OptIn(UnstableApi::class)
internal class PlayerStream(
    private val player: JularrMedia3Player,
    private val account: CurrentAccount,
    private val subtitles: PlayerSubtitles,
    private val onSignedOut: () -> Unit,
) {
    /** Null while no session is open. */
    var url: String? = null
    private var subtitle: MediaItem.SubtitleConfiguration? = null
    private var loading: Job? = null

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
            subtitleConfigurations = listOfNotNull(subtitle),
        )
    }

    /** The server may renew the token with any answer; the stream requests need the new one. */
    fun refreshToken() {
        account.tokens.current?.let { player.updateRequestHeaders(mapOf("Authorization" to "Bearer $it")) }
    }

    /** Loads the wanted subtitle and puts it on the running stream. */
    fun applySubtitle(scope: CoroutineScope, state: PlayerState) {
        val key = state.subtitleKey
        val track = state.tracks.firstOrNull { it.key == key }
        loading?.cancel()
        if (key == null || track == null) {
            subtitle = null
            state.cue = ""
            selectSubtitle()
            return
        }
        loading = scope.launch {
            try {
                subtitle = subtitles.load(state.assetId, key, track.language, state.subtitleShiftMs)
                open(state, player.player.currentPosition.coerceAtLeast(0), player.player.playWhenReady)
            } catch (cancel: CancellationException) {
                throw cancel
            } catch (failure: AppApiException) {
                if (failure.statusCode == 401) onSignedOut() else state.subtitleKey = null
            } catch (_: Exception) {
                state.subtitleKey = null
            }
        }
    }

    fun selectSubtitle() = subtitles.select(player.player, subtitle != null)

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
        subtitle = null
        loading?.cancel()
        subtitles.clear()
    }
}
