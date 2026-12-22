package de.juloc.jularr.phone.player

import de.juloc.jularr.core.api.playbackextras.TvV1PlaybackExtrasClient
import de.juloc.jularr.core.api.tvlegacy.TvV1LegacyFeaturesClient
import de.juloc.jularr.core.app.player.Tracks
import de.juloc.jularr.core.app.player.loadNeighbours
import de.juloc.jularr.phone.session.CurrentAccount
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.launch

/**
 * The extra facts of a file, each on its own: a missing one never keeps the video from playing. A missing trickplay or a
 * forbidden route just leaves that feature out.
 */
internal class PlayerContent(private val account: CurrentAccount, private val legacy: TvV1LegacyFeaturesClient) {
    private val extras: TvV1PlaybackExtrasClient = account.playbackExtras

    fun load(scope: CoroutineScope, state: PlayerState, onChanged: () -> Unit) {
        val id = state.assetId
        scope.launch {
            val found = loadNeighbours(id) { legacy.playbackAsset(it) }
            state.neighbours = found
            onChanged()
            val current = found.current ?: return@launch
            val season = current.parentUnitNumber?.toInt() ?: return@launch
            quietly { state.episodes = account.catalog.episodes(current.workId, season) }
        }
        scope.launch {
            quietly { state.preferences = extras.preferences() }
            quietly { state.markers = extras.markers(id) }
            onChanged()
        }
        scope.launch { quietly { state.chapters = extras.chapters(id) } }
        scope.launch {
            quietly {
                val tracks = extras.tracks(id)
                state.tracks = tracks
                if (state.audioKey == null) state.audioKey = Tracks.selectedKey(tracks, audio = true)
                if (state.subtitleKey == null) state.subtitleKey = Tracks.selectedKey(tracks, audio = false)
                onChanged()
            }
        }
        scope.launch {
            quietly { state.sheets = PreviewSheets(extras.trickplay(id)) { extras.trickplaySheet(id, it) } }
        }
    }

    private suspend fun quietly(ask: suspend () -> Unit) {
        try {
            ask()
        } catch (cancel: CancellationException) {
            throw cancel
        } catch (_: Exception) {
            // The feature stays out.
        }
    }
}
