package de.juloc.jularr.phone.ui

import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.luminance

/** The six accent colours, the default first: the ones the TV offers. */
internal val Accents = listOf("#f1f1f4", "#4c8dff", "#8b7bff", "#22c3b4", "#ff6b9a", "#ffc24b")

/** The colour rules of the accent, the TV's. */
internal object PhoneAccent {
    val OnLight = Color(0xFF17181C)
    const val READABLE = 4.5f
    private val LightShades = listOf(0.8f, 0.75f, 0.7f, 0.65f, 0.6f)
    private const val BRIGHT_SHADE = 0.88f

    /**
     * The accents are made for a dark page. On a light one they are taken as dark as white text needs; one that would lose its
     * colour that way (gold) keeps it and carries dark text. The default white turns into the text colour.
     */
    fun of(hex: String, light: Boolean): Color {
        val color = Color(0xFF000000L or hex.removePrefix("#").toLong(16))
        if (!light) return color
        if (hex == Accents.first()) return OnLight
        return LightShades.map { color.shaded(it) }.firstOrNull { contrast(it, Color.White) >= READABLE } ?: color.shaded(BRIGHT_SHADE)
    }

    /** White on a dark fill, dark on a bright one. */
    fun contentOn(fill: Color): Color = if (contrast(fill, Color.White) >= READABLE) Color.White else OnLight

    fun contrast(a: Color, b: Color): Float {
        val (low, high) = listOf(a.luminance(), b.luminance()).sorted()
        return (high + 0.05f) / (low + 0.05f)
    }

    private fun Color.shaded(factor: Float) = Color(red * factor, green * factor, blue * factor)
}
