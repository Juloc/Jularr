package de.juloc.jularr.tv.subtitles

import android.content.Context

enum class SubtitleSize { SMALL, MEDIUM, LARGE, HUGE }
enum class SubtitleColor { WHITE, YELLOW, GREY }
enum class SubtitleBackground { OFF, LIGHT, DARK, BLACK }
enum class SubtitleOutline { NONE, SHADOW, OUTLINE }
enum class SubtitlePosition { BOTTOM, RAISED, HIGH }
enum class SecondPlace { ABOVE, TOP }

enum class AppearanceField { SIZE, COLOR, BACKGROUND, OUTLINE, POSITION, SECOND_PLACE, SECOND_SIZE, SECOND_COLOR }

/** How this TV shows subtitles. */
data class SubtitleAppearance(
    val size: SubtitleSize = SubtitleSize.MEDIUM,
    val color: SubtitleColor = SubtitleColor.WHITE,
    val background: SubtitleBackground = SubtitleBackground.OFF,
    val outline: SubtitleOutline = SubtitleOutline.SHADOW,
    val position: SubtitlePosition = SubtitlePosition.BOTTOM,
    val secondPlace: SecondPlace = SecondPlace.ABOVE,
    val secondSize: SubtitleSize = SubtitleSize.SMALL,
    val secondColor: SubtitleColor = SubtitleColor.YELLOW,
    /** Styled tracks (anime signs and songs) are drawn as their file says. */
    val keepOriginalStyle: Boolean = true,
) {
    /** The next value of [field] in [direction]; the ends stay. */
    fun step(field: AppearanceField, direction: Int): SubtitleAppearance = when (field) {
        AppearanceField.SIZE -> copy(size = next(size, direction))
        AppearanceField.COLOR -> copy(color = next(color, direction))
        AppearanceField.BACKGROUND -> copy(background = next(background, direction))
        AppearanceField.OUTLINE -> copy(outline = next(outline, direction))
        AppearanceField.POSITION -> copy(position = next(position, direction))
        AppearanceField.SECOND_PLACE -> copy(secondPlace = next(secondPlace, direction))
        AppearanceField.SECOND_SIZE -> copy(secondSize = next(secondSize, direction))
        AppearanceField.SECOND_COLOR -> copy(secondColor = next(secondColor, direction))
    }

    /** "Reset" of the appearance panel: the second subtitle's look has its own panel and stays. */
    fun reset(): SubtitleAppearance =
        SubtitleAppearance(secondPlace = secondPlace, secondSize = secondSize, secondColor = secondColor)

    private inline fun <reified T : Enum<T>> next(value: T, direction: Int): T {
        val all = enumValues<T>()
        return all[(value.ordinal + direction).coerceIn(0, all.lastIndex)]
    }
}

/** Keeps the appearance on this TV. Size and colour keep the keys the player used before. */
internal class SubtitlePrefs(context: Context) {
    private val store = context.getSharedPreferences("jularr_tv_player", Context.MODE_PRIVATE)

    fun load(): SubtitleAppearance {
        val base = SubtitleAppearance()
        return SubtitleAppearance(
            size = read("subtitle_size", base.size),
            color = read("subtitle_color", base.color),
            background = read("subtitle_background", base.background),
            outline = read("subtitle_outline", base.outline),
            position = read("subtitle_position", base.position),
            secondPlace = read("subtitle_second_place", base.secondPlace),
            secondSize = read("subtitle_second_size", base.secondSize),
            secondColor = read("subtitle_second_color", base.secondColor),
            keepOriginalStyle = store.getBoolean("subtitle_original_style", base.keepOriginalStyle),
        )
    }

    fun save(value: SubtitleAppearance) {
        store.edit()
            .putString("subtitle_size", value.size.name)
            .putString("subtitle_color", value.color.name)
            .putString("subtitle_background", value.background.name)
            .putString("subtitle_outline", value.outline.name)
            .putString("subtitle_position", value.position.name)
            .putString("subtitle_second_place", value.secondPlace.name)
            .putString("subtitle_second_size", value.secondSize.name)
            .putString("subtitle_second_color", value.secondColor.name)
            .putBoolean("subtitle_original_style", value.keepOriginalStyle)
            .apply()
    }

    private inline fun <reified T : Enum<T>> read(key: String, fallback: T): T =
        enumValues<T>().firstOrNull { it.name == store.getString(key, null) } ?: fallback
}
