package de.juloc.jularr.tv.player

import android.content.Context
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue

/** The picture settings that belong to this TV, not to the profile. */
internal class PlayerPrefs(context: Context) {
    private val store = context.getSharedPreferences("jularr_tv_player", Context.MODE_PRIVATE)

    var size by mutableStateOf(read("subtitle_size", SubtitleSize.MEDIUM))
        private set
    var color by mutableStateOf(read("subtitle_color", SubtitleColor.WHITE))
        private set
    var format by mutableStateOf(read("video_format", VideoFormat.FIT))
        private set

    fun chooseSize(value: SubtitleSize) {
        size = value
        write("subtitle_size", value.name)
    }

    fun chooseColor(value: SubtitleColor) {
        color = value
        write("subtitle_color", value.name)
    }

    fun chooseFormat(value: VideoFormat) {
        format = value
        write("video_format", value.name)
    }

    private inline fun <reified T : Enum<T>> read(key: String, fallback: T): T =
        enumValues<T>().firstOrNull { it.name == store.getString(key, null) } ?: fallback

    private fun write(key: String, value: String) = store.edit().putString(key, value).apply()
}
