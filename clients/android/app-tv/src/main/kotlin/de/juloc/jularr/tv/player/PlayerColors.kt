package de.juloc.jularr.tv.player

import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import de.juloc.jularr.tv.TvAccent
import de.juloc.jularr.tv.settings.ThemeChoice

/** Every colour of the player in one place. It is always dark; only the accent follows the choice made on this TV. */
internal object PlayerColors {
    val Text = Color(0xFFECECF0)
    val TextSoft = Color(0xFFD3D4DA)
    val TextMuted = Color(0xFFA5A6AE)
    val TextQuiet = Color(0xFF8D8E96)

    /** A focused button or row: the accent with content that reads on it. */
    val Focus: Color get() = TvAccent.of(ThemeChoice.theme.accent, light = false)
    val OnFocus: Color get() = TvAccent.contentOn(Focus)
    val OnFocusSoft: Color get() = OnFocus.copy(alpha = 0.75f)

    val Button = Color(0x24FFFFFF)
    val Panel = Color(0xFF1B1C21)
    val Dim = Color(0xA60F1013)
    val Placeholder = Color(0xFF24262C)

    val Played: Color get() = Focus
    val Track = Color(0x4DFFFFFF)
    val Knob = Color.White

    val Spinner = Color(0xFFF2F2F4)
    val SubtitleWhite = Color.White
    val SubtitleYellow = Color(0xFFFFE45C)
    val SubtitleShadow = Color.Black
    val SubtitleGrey = Color(0xFFB9BAC0)
    val SubtitleBoxLight = Color(0x59000000)
    val SubtitleBoxDark = Color(0xBB000000)
    val SubtitleBoxBlack = Color.Black

    /** Beside a subtitle panel the picture stays readable: what is changed there is seen at once. */
    val DimLight = Color(0x550A0C10)

    val TopShade = Brush.verticalGradient(listOf(Color(0xB8000000), Color.Transparent))
    val BottomShade = Brush.verticalGradient(listOf(Color.Transparent, Color(0x99000000), Color(0xE0000000)))
    val EndShade = Brush.horizontalGradient(0.45f to Color.Transparent, 0.75f to Color(0xC7000000), 1f to Color(0xF0000000))
}
