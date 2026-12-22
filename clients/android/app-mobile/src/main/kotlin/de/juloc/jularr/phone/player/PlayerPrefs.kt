package de.juloc.jularr.phone.player

import android.content.Context
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue

internal enum class SubtitleSize { SMALL, MEDIUM, LARGE }

internal enum class SubtitleColor { WHITE, YELLOW }

internal enum class SubtitleBack { SHADOW, BOX }

/** The picture settings that belong to this phone, not to the profile. */
internal class PlayerPrefs(context: Context) {
    private val store = context.getSharedPreferences("jularr_mobile_player", Context.MODE_PRIVATE)

    var size by mutableStateOf(read("subtitle_size", SubtitleSize.MEDIUM))
        private set
    var color by mutableStateOf(read("subtitle_color", SubtitleColor.WHITE))
        private set
    var back by mutableStateOf(read("subtitle_back", SubtitleBack.SHADOW))
        private set
    /** Pinched out: the picture fills the screen and loses its edges. */
    var fill by mutableStateOf(store.getBoolean("fill", false))
        private set

    fun chooseSize(value: SubtitleSize) {
        size = value
        write("subtitle_size", value.name)
    }

    fun chooseColor(value: SubtitleColor) {
        color = value
        write("subtitle_color", value.name)
    }

    fun chooseBack(value: SubtitleBack) {
        back = value
        write("subtitle_back", value.name)
    }

    fun chooseFill(value: Boolean) {
        if (value == fill) return
        fill = value
        store.edit().putBoolean("fill", value).apply()
    }

    private inline fun <reified T : Enum<T>> read(key: String, fallback: T): T =
        enumValues<T>().firstOrNull { it.name == store.getString(key, null) } ?: fallback

    private fun write(key: String, value: String) = store.edit().putString(key, value).apply()
}
