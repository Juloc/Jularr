package de.juloc.jularr.core.app.texts

import android.content.Context
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import org.json.JSONObject
import java.util.Locale

/** The server's texts and the language they are in. */
data class TextSet(val texts: Map<String, String> = emptyMap(), val locale: Locale = Locale.getDefault())

/**
 * The app's texts come from the server (keys `mobile.*`, in the profile's language). The app's own strings.xml is only the
 * fallback before a server is known, for an old server or a key it does not know.
 */
object Texts {
    /** What the server is asked for. */
    const val PREFIX = "mobile."
    private const val PREFERENCES = "jularr_mobile_texts"
    private const val KEY_TEXTS = "texts"
    private const val KEY_LOCALE = "locale"

    private val state = MutableStateFlow(TextSet())
    val current: StateFlow<TextSet> = state

    /** The last texts the server sent, so the app starts in the right language even before it reaches the server. */
    fun restore(context: Context) {
        val preferences = context.getSharedPreferences(PREFERENCES, Context.MODE_PRIVATE)
        val stored = preferences.getString(KEY_TEXTS, null) ?: return
        state.value = TextSet(
            runCatching { TextFormat.parse(JSONObject(stored)) }.getOrDefault(emptyMap()),
            TextFormat.localeOf(preferences.getString(KEY_LOCALE, null)),
        )
    }

    fun replace(context: Context, locale: String, texts: Map<String, String>) {
        state.value = TextSet(texts, TextFormat.localeOf(locale))
        context.getSharedPreferences(PREFERENCES, Context.MODE_PRIVATE).edit()
            .putString(KEY_TEXTS, JSONObject(texts).toString()).putString(KEY_LOCALE, locale).apply()
    }
}
