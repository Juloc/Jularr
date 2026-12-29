package de.juloc.jularr.phone.ui

import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.material3.LocalContentColor
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.darkColorScheme
import androidx.compose.material3.lightColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.graphics.Color

/** Every colour of the app. */
internal data class PhoneColors(
    val light: Boolean,
    val background: Color,
    val surface: Color,
    val high: Color,
    val sheet: Color,
    val text: Color,
    val muted: Color,
    /** Secondary facts, a little brighter than [muted] on the dark page. */
    val meta: Color,
    /** The quiet fill of soft buttons, fields and the chosen pill. */
    val soft: Color,
    val accent: Color,
    val onAccent: Color,
    val error: Color,
    val brand: Color,
    /** What stands on a fill of [text], such as a filter that is on. */
    val onText: Color,
    /** The dark pill on a picture and what stands on it. */
    val mark: Color,
    val onMark: Color,
)

internal fun phoneColors(light: Boolean, accentHex: String): PhoneColors {
    val accent = PhoneAccent.of(accentHex, light)
    val onAccent = PhoneAccent.contentOn(accent)
    return if (light) {
        PhoneColors(
            light = true, background = Color(0xFFF3F3F5), surface = Color(0xFFFFFFFF), high = Color(0xFFE3E3E7),
            sheet = Color(0xFFFFFFFF), text = PhoneAccent.OnLight, muted = Color(0xFF55575F), meta = Color(0xFF55575F), soft = Color(0x12000000),
            accent = accent, onAccent = onAccent, error = Color(0xFFB3261E), brand = Color(0xFF8040F7), onText = Color.White,
            mark = Color(0xE0FFFFFF), onMark = PhoneAccent.OnLight,
        )
    } else {
        PhoneColors(
            light = false, background = Color(0xFF0F1013), surface = Color(0xFF16191F), high = Color(0xFF24262C),
            sheet = Color(0xFF1B1C21), text = Color(0xFFF2F2F4), muted = Color(0xFFA5A6AE), meta = Color(0xFFC0C1C9), soft = Color(0x1FFFFFFF),
            accent = accent, onAccent = onAccent, error = Color(0xFFFF8A8A), brand = Color(0xFF9A70FF), onText = Color(0xFF16171B),
            mark = Color(0xD90F1013), onMark = Color.White,
        )
    }
}

/** What lies on a cover: the same in the light and the dark look. */
internal object CoverColors {
    val There = Color(0xFF4ADE80)
    val OnThere = Color(0xFF052E16)
    val Partly = Color(0xFFFBBF5C)
    val OnPartly = Color(0xFF3B1D04)
    val Glass = Color(0x660F1013)
    val GlassEdge = Color(0x40FFFFFF)
    /** The website's favourite colour: --cat-3 of its dark look, mixed with a fifth of white. */
    val Favourite = Color(0xFFFFA5D4)
    val FavouriteOnLight = Color(0xFFDB2777)
}

/** The number on the filter button, the same in the light and the dark look. */
internal val FilterBadge = Color(0xFF8040F7)

/** The circles of the accounts on this phone, in the order they were added. */
private val AccountColors = listOf(Color(0xFF5B6BD6), Color(0xFFB45329), Color(0xFF2F7D5B), Color(0xFF8E5AB5), Color(0xFF2B7C99))

internal fun accountColor(index: Int): Color = AccountColors[index.coerceAtLeast(0) % AccountColors.size]

private val LocalPhoneColors = staticCompositionLocalOf { phoneColors(false, Accents.first()) }

internal object Phone {
    val colors: PhoneColors
        @Composable get() = LocalPhoneColors.current
}

@Composable
internal fun isLightLook(look: Look): Boolean = when (look.mode) {
    ThemeMode.DARK -> false
    ThemeMode.LIGHT -> true
    ThemeMode.PHONE -> !isSystemInDarkTheme()
}

/**
 * The quiet colours of a dark sheet that lets the picture through: brighter words and a fainter fill, so they keep a contrast
 * of 4.5:1 even over a white picture.
 */
private fun PhoneColors.overPicture(): PhoneColors = copy(muted = Color(0xFFD0D1D8), soft = Color(0x1AFFFFFF))

@Composable
internal fun PhoneTheme(look: Look = ThemeChoice.look, seeThrough: Boolean = false, content: @Composable () -> Unit) {
    val plain = phoneColors(isLightLook(look), look.accent)
    val colors = if (seeThrough) plain.overPicture() else plain
    val scheme = (if (colors.light) lightColorScheme() else darkColorScheme()).copy(
        primary = colors.accent,
        onPrimary = colors.onAccent,
        secondary = colors.accent,
        onSecondary = colors.onAccent,
        background = colors.background,
        onBackground = colors.text,
        surface = colors.surface,
        onSurface = colors.text,
        surfaceVariant = colors.high,
        onSurfaceVariant = colors.muted,
        error = colors.error,
    )
    MaterialTheme(colorScheme = scheme) {
        CompositionLocalProvider(LocalPhoneColors provides colors, LocalContentColor provides colors.text, content = content)
    }
}
