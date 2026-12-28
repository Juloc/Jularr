package de.juloc.jularr.tv.player

import android.content.Context
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue

/** The picture settings that belong to this TV, not to the profile. */
internal class PlayerPrefs(context: Context) {
    private val store = context.getSharedPreferences("jularr_tv_player", Context.MODE_PRIVATE)

    var format by mutableStateOf(read("video_format", VideoFormat.FIT))
        private set

    fun chooseFormat(value: VideoFormat) {
        format = value
        write("video_format", value.name)
    }

    private inline fun <reified T : Enum<T>> read(key: String, fallback: T): T =
        enumValues<T>().firstOrNull { it.name == store.getString(key, null) } ?: fallback

    private fun write(key: String, value: String) = store.edit().putString(key, value).apply()
}
