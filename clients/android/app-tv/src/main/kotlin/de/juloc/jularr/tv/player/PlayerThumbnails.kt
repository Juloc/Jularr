package de.juloc.jularr.tv.player

import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.util.LruCache
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.produceState
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.unit.IntOffset
import androidx.compose.ui.unit.IntSize
import de.juloc.jularr.core.api.playbackextras.TvV1Trickplay
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext

/** The server's preview pictures of one video: a few decoded sheets, shared by the seek preview and the chapter row. */
internal class PlayerThumbnails(val trickplay: TvV1Trickplay, private val load: suspend (sheet: Int) -> ByteArray) {
    private val sheets = LruCache<Int, Bitmap>(3)

    // The preview and the chapter cards ask for the same sheet at once; one loads it for all.
    private val loading = HashMap<Int, Mutex>()

    suspend fun sheet(index: Int): Bitmap? = sheets.get(index)
        ?: loading.getOrPut(index) { Mutex() }.withLock { sheets.get(index) ?: fetch(index) }

    private suspend fun fetch(index: Int): Bitmap? = try {
        val bytes = load(index)
        withContext(Dispatchers.Default) {
            val options = BitmapFactory.Options().apply { inPreferredConfig = Bitmap.Config.RGB_565 }
            BitmapFactory.decodeByteArray(bytes, 0, bytes.size, options)
        }?.also { sheets.put(index, it) }
    } catch (cancel: CancellationException) {
        throw cancel
    } catch (_: Exception) {
        null // A missing sheet leaves the placeholder; playback is not affected.
    }
}

/** The preview picture at [positionMs], cut out of its sheet while drawing. */
@Composable
internal fun PlayerThumbnail(thumbnails: PlayerThumbnails, positionMs: Long, modifier: Modifier = Modifier) {
    val tile = thumbnails.trickplay.previewAt(positionMs.coerceAtLeast(0))
    val sheet by produceState<Pair<Int, Bitmap>?>(null, thumbnails, tile.sheetIndex) {
        value = thumbnails.sheet(tile.sheetIndex)?.let { tile.sheetIndex to it }
    }
    Canvas(modifier.background(PlayerColors.Placeholder)) {
        val bitmap = sheet?.takeIf { it.first == tile.sheetIndex }?.second ?: return@Canvas
        if (tile.x + tile.width > bitmap.width || tile.y + tile.height > bitmap.height) return@Canvas
        drawImage(
            image = bitmap.asImageBitmap(),
            srcOffset = IntOffset(tile.x, tile.y),
            srcSize = IntSize(tile.width, tile.height),
            dstSize = IntSize(size.width.toInt(), size.height.toInt()),
        )
    }
}
