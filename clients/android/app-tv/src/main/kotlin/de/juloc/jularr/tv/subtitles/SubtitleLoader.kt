package de.juloc.jularr.tv.subtitles

import android.content.Context
import de.juloc.jularr.core.api.AppApiException
import de.juloc.jularr.core.api.playbackextras.TvV1PlaybackExtrasClient
import de.juloc.jularr.core.api.playbackextras.TvV1PlaybackTrack
import de.juloc.jularr.core.api.playbackextras.TvV1SubtitleClient
import de.juloc.jularr.core.player.subtitles.SubtitleTiming
import de.juloc.jularr.core.player.subtitles.parseWebVtt
import de.juloc.jularr.core.player.subtitles.readMatroskaPictures
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.withContext
import java.io.File
import kotlin.coroutines.coroutineContext

private const val FONTS_LIMIT_BYTES = 40L * 1024 * 1024

/** Fetches a track of one video and makes the layer that shows it. */
internal class SubtitleLoader(
    private val context: Context,
    private val mediaAssetId: Long,
    private val extras: TvV1PlaybackExtrasClient,
    private val server: TvV1SubtitleClient,
    private val onStyledResized: () -> Unit,
    private val onStyledFailure: (key: String) -> Unit,
) {
    suspend fun load(track: TvV1PlaybackTrack, styled: Boolean, timing: SubtitleTiming): SubtitleLayer {
        if (track.isPicture) return pictures(track, timing)
        if (styled && track.isStyled) styled(track, timing)?.let { return it }
        val text = extras.subtitleVtt(mediaAssetId, track.key)
        return withContext(Dispatchers.Default) { TextLayer(parseWebVtt(text.toByteArray(Charsets.UTF_8)), timing) }
    }

    private suspend fun pictures(track: TvV1PlaybackTrack, timing: SubtitleTiming): SubtitleLayer {
        val file = withContext(Dispatchers.IO) { File.createTempFile(FILE_PREFIX, ".bin", context.cacheDir) }
        var read = false
        try {
            val pictures = server.pictures(mediaAssetId, track.key) { stream ->
                readMatroskaPictures(stream, file) { !Thread.currentThread().isInterrupted }
            }
            read = true
            return PictureLayer(pictures, timing)
        } finally {
            if (!read) file.delete()
        }
    }

    /** Null when libass cannot show it: the plain text does then. */
    private suspend fun styled(track: TvV1PlaybackTrack, timing: SubtitleTiming): SubtitleLayer? = try {
        val text = server.styledText(mediaAssetId, track.key)
        StyledLayer.load(context, text, fonts(), timing, onStyledResized) { onStyledFailure(track.key) }
    } catch (cancel: CancellationException) {
        throw cancel
    } catch (failure: AppApiException) {
        if (failure.statusCode == 401) throw failure
        null
    } catch (failure: Throwable) {
        null
    }

    /** Without the file's fonts the system's take their place. */
    private suspend fun fonts(): List<Pair<String, ByteArray>> = try {
        var total = 0L
        server.fonts(mediaAssetId).mapNotNull { font ->
            coroutineContext.ensureActive()
            total += font.sizeBytes
            if (total > FONTS_LIMIT_BYTES) null else font.name to server.font(mediaAssetId, font.index)
        }
    } catch (cancel: CancellationException) {
        throw cancel
    } catch (failure: AppApiException) {
        if (failure.statusCode == 401) throw failure
        emptyList()
    } catch (_: Exception) {
        emptyList()
    }

    companion object {
        private const val FILE_PREFIX = "jularr-tv-pictures-"

        /** Pictures a stopped app left behind. */
        fun sweep(context: Context) {
            context.cacheDir.listFiles { file -> file.name.startsWith(FILE_PREFIX) }?.forEach { it.delete() }
        }
    }
}
