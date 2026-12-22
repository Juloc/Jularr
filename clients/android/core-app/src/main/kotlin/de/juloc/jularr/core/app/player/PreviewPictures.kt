package de.juloc.jularr.core.app.player

import de.juloc.jularr.core.api.playbackextras.TvV1Trickplay
import de.juloc.jularr.core.api.playbackextras.TvV1TrickplayTile

/** Where the picture of a moment lies in the server's sheets; null when it does not fit the loaded sheet. */
object PreviewPictures {
    fun tile(trickplay: TvV1Trickplay, positionMs: Long): TvV1TrickplayTile = trickplay.previewAt(positionMs.coerceAtLeast(0))

    fun fits(tile: TvV1TrickplayTile, sheetWidth: Int, sheetHeight: Int): Boolean =
        tile.x + tile.width <= sheetWidth && tile.y + tile.height <= sheetHeight
}
