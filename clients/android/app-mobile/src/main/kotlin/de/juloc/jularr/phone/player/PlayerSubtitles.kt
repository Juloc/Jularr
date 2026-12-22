package de.juloc.jularr.phone.player

import android.content.Context
import android.net.Uri
import androidx.media3.common.C
import androidx.media3.common.MediaItem
import androidx.media3.common.MimeTypes
import androidx.media3.common.Player
import androidx.media3.common.TrackSelectionOverride
import de.juloc.jularr.core.api.playbackextras.TvV1PlaybackExtrasClient
import de.juloc.jularr.core.app.player.SubtitleShift
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import java.io.File

/** Loads the chosen subtitle from the server, shifted as wanted, into a private file Media3 reads. */
internal class PlayerSubtitles(context: Context, private val extras: TvV1PlaybackExtrasClient) {
    private val folder = File(context.cacheDir, "player-subtitles")
    private val texts = HashMap<String, String>()
    private var count = 0

    suspend fun load(assetId: Long, key: String, language: String?, shiftMs: Int): MediaItem.SubtitleConfiguration {
        val text = texts["$assetId/$key"] ?: extras.subtitleVtt(assetId, key).also { texts["$assetId/$key"] = it }
        val file = File(folder, "${count++}.vtt")
        withContext(Dispatchers.IO) {
            folder.mkdirs()
            file.writeText(SubtitleShift.apply(text, shiftMs), Charsets.UTF_8)
        }
        return MediaItem.SubtitleConfiguration.Builder(Uri.fromFile(file))
            .setMimeType(MimeTypes.TEXT_VTT)
            .setId(ID)
            .setLanguage(language)
            .setSelectionFlags(C.SELECTION_FLAG_DEFAULT)
            .build()
    }

    fun clear() {
        texts.clear()
        folder.listFiles()?.forEach { it.delete() }
    }

    /** Draws exactly the loaded subtitle, never one inside the file. */
    fun select(player: Player, on: Boolean) {
        val ours = player.currentTracks.groups.firstOrNull {
            it.type == C.TRACK_TYPE_TEXT && it.getTrackFormat(0).id?.endsWith(ID) == true
        }
        val builder = player.trackSelectionParameters.buildUpon()
            .clearOverridesOfType(C.TRACK_TYPE_TEXT)
            .setTrackTypeDisabled(C.TRACK_TYPE_TEXT, !on)
        if (on && ours != null) builder.addOverride(TrackSelectionOverride(ours.mediaTrackGroup, 0))
        val wanted = builder.build()
        if (wanted != player.trackSelectionParameters) player.trackSelectionParameters = wanted
    }

    private companion object {
        const val ID = "jularr-sub"
    }
}
