package de.juloc.jularr.tv

import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.remember
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.tv.material3.ColorScheme
import androidx.tv.material3.LocalContentColor
import androidx.tv.material3.MaterialTheme
import androidx.tv.material3.darkColorScheme

/**
 * The app-wide dark TV theme. tv-material3 defaults to a light scheme, which painted the sidebar white and
 * row titles dark-on-dark; every screen now reads its surfaces and text from this scheme instead.
 * Accent and muted text come from the shared player tokens, so TV, phone and player agree.
 */
internal fun jularrTvColorScheme(design: TvPlayerDesign): ColorScheme = darkColorScheme(
    primary = design.accent,
    onPrimary = TvPalette.Background,
    primaryContainer = design.accent.copy(alpha = 0.22f),
    onPrimaryContainer = TvPalette.OnSurface,
    secondary = design.focus,
    onSecondary = TvPalette.Background,
    secondaryContainer = TvPalette.SurfaceHigh,
    onSecondaryContainer = TvPalette.OnSurface,
    background = TvPalette.Background,
    onBackground = TvPalette.OnSurface,
    surface = TvPalette.Surface,
    onSurface = TvPalette.OnSurface,
    surfaceVariant = TvPalette.SurfaceHigh,
    onSurfaceVariant = design.muted,
    inverseSurface = TvPalette.OnSurface,
    inverseOnSurface = TvPalette.Background,
    border = TvPalette.OnSurface,
    borderVariant = TvPalette.SurfaceHigh,
    scrim = Color.Black.copy(alpha = 0.6f),
)

internal object TvPalette {
    val Background = Color(0xFF0F1013)
    val Surface = Color(0xFF16191F)
    val SurfaceHigh = Color(0xFF24262C)
    val OnSurface = Color(0xFFF2F2F4)
    /** The circles of the accounts on this TV, in the order they were added. */
    private val AccountColors = listOf(Color(0xFF5B6BD6), Color(0xFFB45329), Color(0xFF2F7D5B), Color(0xFF8E5AB5), Color(0xFF2B7C99))

    fun accountColor(index: Int): Color = AccountColors[index.coerceAtLeast(0) % AccountColors.size]
}

@Composable
internal fun JularrTvTheme(content: @Composable () -> Unit) {
    val context = LocalContext.current
    val accent = TvLook.accent // read here, so a new accent from the server redraws the app
    val scheme = remember(context, accent) { jularrTvColorScheme(TvPlayerDesignLoader.load(context)) }
    MaterialTheme(colorScheme = scheme) {
        // tv-material3 text outside a Surface defaults to black; on this dark app it must default to light.
        CompositionLocalProvider(LocalContentColor provides scheme.onSurface, content = content)
    }
}
