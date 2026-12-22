package de.juloc.jularr.tv

import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.remember
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.luminance
import androidx.compose.ui.platform.LocalContext
import androidx.tv.material3.ColorScheme
import androidx.tv.material3.LocalContentColor
import androidx.tv.material3.MaterialTheme
import androidx.tv.material3.darkColorScheme
import androidx.tv.material3.lightColorScheme
import de.juloc.jularr.tv.settings.Accents
import de.juloc.jularr.tv.settings.Theme
import de.juloc.jularr.tv.settings.ThemeChoice

/**
 * The app-wide TV theme, dark or light with the accent chosen on this TV. Every screen reads its surfaces and text from here.
 * The accent is the "inverse" pair: the focused button or row, the focus line and the progress all use it.
 */
internal fun jularrTvColorScheme(theme: Theme, darkMuted: Color): ColorScheme {
    val light = theme.light
    val page = if (light) TvPalette.LightBackground else TvPalette.Background
    val high = if (light) TvPalette.LightSurfaceHigh else TvPalette.SurfaceHigh
    val text = if (light) TvPalette.OnLight else TvPalette.OnSurface
    val accent = TvAccent.of(theme.accent, light)
    val onAccent = TvAccent.contentOn(accent)
    return (if (light) lightColorScheme() else darkColorScheme()).copy(
        primary = accent,
        onPrimary = onAccent,
        primaryContainer = accent.copy(alpha = 0.22f),
        onPrimaryContainer = text,
        secondary = accent,
        onSecondary = onAccent,
        secondaryContainer = high,
        onSecondaryContainer = text,
        background = page,
        onBackground = text,
        surface = if (light) TvPalette.LightSurface else TvPalette.Surface,
        onSurface = text,
        surfaceVariant = high,
        onSurfaceVariant = if (light) TvPalette.LightMuted else darkMuted,
        inverseSurface = accent,
        inverseOnSurface = onAccent,
        border = text,
        borderVariant = high,
        scrim = Color.Black.copy(alpha = 0.6f),
    )
}

/** Pure colour rules of the accent. */
internal object TvAccent {
    /**
     * The accents are made for a dark page. On a light one they are taken as dark as white text needs; one that would lose its
     * colour that way (gold) keeps it and carries dark text. The default white turns into the text colour.
     */
    fun of(hex: String, light: Boolean): Color {
        val color = Color(0xFF000000L or hex.removePrefix("#").toLong(16))
        if (!light) return color
        if (hex == Accents.first()) return TvPalette.OnLight
        return LightShades.map(color::shaded).firstOrNull { contrast(it, Color.White) >= READABLE } ?: color.shaded(BRIGHT_SHADE)
    }

    /** White on a dark fill, dark on a bright one. */
    fun contentOn(fill: Color): Color = if (contrast(fill, Color.White) >= READABLE) Color.White else TvPalette.OnLight

    fun contrast(a: Color, b: Color): Float {
        val (low, high) = listOf(a.luminance(), b.luminance()).sorted()
        return (high + 0.05f) / (low + 0.05f)
    }

    const val READABLE = 4.5f
    private val LightShades = listOf(0.8f, 0.75f, 0.7f, 0.65f, 0.6f)
    private const val BRIGHT_SHADE = 0.88f
}

private fun Color.shaded(factor: Float) = Color(red * factor, green * factor, blue * factor)

internal object TvPalette {
    val Background = Color(0xFF0F1013)
    val Surface = Color(0xFF16191F)
    val SurfaceHigh = Color(0xFF24262C)
    val OnSurface = Color(0xFFF2F2F4)

    val LightBackground = Color(0xFFF3F3F5)
    val LightSurface = Color(0xFFFFFFFF)
    val LightSurfaceHigh = Color(0xFFE3E3E7)
    val LightMuted = Color(0xFF55575F)
    val OnLight = Color(0xFF17181C)

    /** The circles of the accounts on this TV, in the order they were added. */
    private val AccountColors = listOf(Color(0xFF5B6BD6), Color(0xFFB45329), Color(0xFF2F7D5B), Color(0xFF8E5AB5), Color(0xFF2B7C99))

    fun accountColor(index: Int): Color = AccountColors[index.coerceAtLeast(0) % AccountColors.size]
}

/** [alwaysDark] is for the player: a film is watched on black whatever the menus look like. */
@Composable
internal fun JularrTvTheme(alwaysDark: Boolean = false, content: @Composable () -> Unit) {
    val context = LocalContext.current
    val chosen = ThemeChoice.theme
    val theme = if (alwaysDark) chosen.copy(light = false) else chosen
    val scheme = remember(context, theme) { jularrTvColorScheme(theme, TvPlayerDesignLoader.load(context).muted) }
    MaterialTheme(colorScheme = scheme) {
        // tv-material3 text outside a Surface defaults to black; it must follow the theme.
        CompositionLocalProvider(LocalContentColor provides scheme.onSurface, content = content)
    }
}
