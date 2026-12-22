package de.juloc.jularr.phone.player

import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.util.LruCache
import de.juloc.jularr.core.api.playbackextras.TvV1Trickplay
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

/** The server's preview pictures of one video: a few decoded sheets, shared by the seek preview and the chapters. */
internal class PreviewSheets(val trickplay: TvV1Trickplay, private val load: suspend (sheet: Int) -> ByteArray) {
    private val sheets = LruCache<Int, Bitmap>(3)

    suspend fun sheet(index: Int): Bitmap? = sheets.get(index) ?: try {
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
