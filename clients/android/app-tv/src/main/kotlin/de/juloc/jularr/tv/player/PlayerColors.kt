package de.juloc.jularr.tv.player

import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color

/** Every colour of the player in one place, so a light look or an accent can come later. */
internal object PlayerColors {
    val Text = Color(0xFFECECF0)
    val TextSoft = Color(0xFFD3D4DA)
    val TextMuted = Color(0xFFA5A6AE)
    val TextQuiet = Color(0xFF8D8E96)

    /** A focused button or row: light with dark content. */
    val Focus = Color(0xFFF1F1F4)
    val OnFocus = Color(0xFF17181C)
    val OnFocusSoft = Color(0xFF45464D)

    val Button = Color(0x24FFFFFF)
    val Panel = Color(0xFF1B1C21)
    val Dim = Color(0xA60F1013)
    val Placeholder = Color(0xFF24262C)

    val Played = Focus
    val Track = Color(0x4DFFFFFF)
    val Knob = Color.White

    val Spinner = Color(0xFFF2F2F4)
    val SubtitleWhite = Color.White
    val SubtitleYellow = Color(0xFFFFE45C)
    val SubtitleShadow = Color.Black

    val TopShade = Brush.verticalGradient(listOf(Color(0xB8000000), Color.Transparent))
    val BottomShade = Brush.verticalGradient(listOf(Color.Transparent, Color(0x99000000), Color(0xE0000000)))
    val EndShade = Brush.horizontalGradient(0.45f to Color.Transparent, 0.75f to Color(0xC7000000), 1f to Color(0xF0000000))
}
