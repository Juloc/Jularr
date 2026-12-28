package de.juloc.jularr.tv.subtitles

import android.content.Context
import de.juloc.jularr.core.api.AppApiException
import de.juloc.jularr.core.api.playbackextras.TvV1PlaybackTrack
import de.juloc.jularr.core.api.playbackextras.TvV1SubtitleClient
import de.juloc.jularr.core.api.playbackextras.TvV1SubtitlePart
import de.juloc.jularr.core.player.subtitles.SubtitleTiming
import de.juloc.jularr.core.player.subtitles.parseWebVtt
import de.juloc.jularr.core.player.subtitles.readMatroskaPictures
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import java.io.File

/** Fetches a track of one video and makes the layer that shows it. */
internal class SubtitleLoader(
    private val context: Context,
    private val mediaAssetId: Long,
    private val server: TvV1SubtitleClient,
    scope: CoroutineScope,
    onUnauthorized: () -> Unit,
    private val onStyledResized: () -> Unit,
    private val onStyledFailure: (key: String) -> Unit,
) {
    private val fonts = SubtitleFonts({ server.fonts(mediaAssetId) }, { server.font(mediaAssetId, it) }, scope, onUnauthorized)

    suspend fun load(track: TvV1PlaybackTrack, styled: Boolean, timing: SubtitleTiming, positionMs: Long): TvV1SubtitlePart<SubtitleLayer> {
        if (track.isPicture) return pictures(track, timing, positionMs)
        if (styled && track.isStyled) styled(track, timing, positionMs)?.let { return it }
        val text = server.text(mediaAssetId, track.key, positionMs)
        val layer = withContext(Dispatchers.Default) { TextLayer(parseWebVtt(text.value.toByteArray(Charsets.UTF_8)), timing) }
        return TvV1SubtitlePart(layer, text.untilMs)
    }

    private suspend fun pictures(track: TvV1PlaybackTrack, timing: SubtitleTiming, positionMs: Long): TvV1SubtitlePart<SubtitleLayer> {
        val file = withContext(Dispatchers.IO) { File.createTempFile(FILE_PREFIX, ".bin", context.cacheDir) }
        var read = false
        try {
            val pictures = server.pictures(mediaAssetId, track.key, positionMs) { stream ->
                readMatroskaPictures(stream, file) { !Thread.currentThread().isInterrupted }
            }
            read = true
            return TvV1SubtitlePart(PictureLayer(pictures.value, timing), pictures.untilMs)
        } finally {
            if (!read) file.delete()
        }
    }

    /** Null when libass cannot show it: the plain text does then. A server that does not answer is no reason for that. */
    private suspend fun styled(track: TvV1PlaybackTrack, timing: SubtitleTiming, positionMs: Long): TvV1SubtitlePart<SubtitleLayer>? = try {
        // Beside the text, not after it.
        fonts.start()
        val text = server.styledText(mediaAssetId, track.key, positionMs)
        val fonted = fonts.fonted { files ->
            StyledLayer.load(context, text.value, files, timing, text.untilMs != null, onStyledResized) {
                onStyledFailure(track.key)
            }
        }
        TvV1SubtitlePart(fonted.layer.also { it.later = fonted.later }, text.untilMs)
    } catch (cancel: CancellationException) {
        throw cancel
    } catch (failure: Throwable) {
        if (isPassing(failure) || (failure as? AppApiException)?.statusCode == 401) throw failure
        null
    }

    companion object {
        private const val FILE_PREFIX = "jularr-tv-pictures-"

        /** Pictures a stopped app left behind. */
        fun sweep(context: Context) {
            context.cacheDir.listFiles { file -> file.name.startsWith(FILE_PREFIX) }?.forEach { it.delete() }
        }
    }
}
