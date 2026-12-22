package de.juloc.jularr.phone.player

import android.graphics.Bitmap
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.produceState
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.unit.IntOffset
import androidx.compose.ui.unit.IntSize
import de.juloc.jularr.core.app.player.PreviewPictures
import de.juloc.jularr.phone.ui.Phone

/** The preview picture of a moment, cut out of its sheet while drawing. */
@Composable
internal fun PreviewPicture(sheets: PreviewSheets?, positionMs: Long, modifier: Modifier = Modifier) {
    val tile = sheets?.let { PreviewPictures.tile(it.trickplay, positionMs) }
    val sheet by produceState<Pair<Int, Bitmap>?>(null, sheets, tile?.sheetIndex) {
        val index = tile?.sheetIndex ?: return@produceState
        value = sheets?.sheet(index)?.let { index to it }
    }
    Canvas(modifier.background(Phone.colors.high)) {
        if (tile == null) return@Canvas
        val bitmap = sheet?.takeIf { it.first == tile.sheetIndex }?.second ?: return@Canvas
        if (!PreviewPictures.fits(tile, bitmap.width, bitmap.height)) return@Canvas
        drawImage(
            image = bitmap.asImageBitmap(),
            srcOffset = IntOffset(tile.x, tile.y),
            srcSize = IntSize(tile.width, tile.height),
            dstSize = IntSize(size.width.toInt(), size.height.toInt()),
        )
    }
}
