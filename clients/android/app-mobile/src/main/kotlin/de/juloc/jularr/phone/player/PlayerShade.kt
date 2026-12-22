package de.juloc.jularr.phone.player

import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color

/** The veils over the picture, which is dark in every theme. */
internal object PlayerShade {
    val Button = Color(0xA60F1013)
    val Panel = Color(0x66000000)
    val Quiet = Color(0x2EFFFFFF)
    val Track = Color(0x4DFFFFFF)
    val Half = Color(0x24FFFFFF)
    val SubtitleBox = Color(0xB3000000)

    /** Darkens the whole picture a little, and more at the top and bottom where the words are. */
    fun Modifier.controlShade(): Modifier = drawBehind {
        drawRect(Color(0x4D000000))
        drawRect(Brush.verticalGradient(0f to Color(0xBB000000), 0.32f to Color.Transparent))
        drawRect(Brush.verticalGradient(0.52f to Color.Transparent, 1f to Color(0xDD000000)))
    }
}
