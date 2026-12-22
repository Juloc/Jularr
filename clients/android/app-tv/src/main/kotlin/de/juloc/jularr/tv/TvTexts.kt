package de.juloc.jularr.tv

import android.content.Context
import androidx.annotation.StringRes
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import de.juloc.jularr.core.api.profile.TvTextsV1
import org.json.JSONObject
import java.util.Locale

/**
 * The TV's texts come from the server (keys `tv.*`, in the profile's language), so a text changed there shows on the TV with no app
 * update. The app's own English texts in strings.xml are only the fallback for an old or unreachable server, or a key it does not know.
 */
object TvTexts {
    private const val PREFERENCES = "jularr_tv_texts"
    private const val KEY_TEXTS = "texts_v1"
    private const val KEY_LOCALE = "locale"

    private var texts by mutableStateOf<Map<String, String>>(emptyMap())

    /** The language the app speaks: names of languages, days and numbers follow the texts, not the TV's own setting. */
    var locale: Locale by mutableStateOf(Locale.getDefault())
        private set

    /** The last texts the server sent, so the TV starts in the right language even before it reaches the server. */
    fun restore(context: Context) {
        val preferences = context.getSharedPreferences(PREFERENCES, Context.MODE_PRIVATE)
        val stored = preferences.getString(KEY_TEXTS, null) ?: return
        locale = TvTextFormat.localeOf(preferences.getString(KEY_LOCALE, null))
        texts = runCatching { TvTextFormat.parse(JSONObject(stored)) }.getOrDefault(emptyMap())
    }

    fun replace(context: Context, next: TvTextsV1) {
        texts = next.texts
        locale = TvTextFormat.localeOf(next.locale)
        context.getSharedPreferences(PREFERENCES, Context.MODE_PRIVATE).edit()
            .putString(KEY_TEXTS, JSONObject(next.texts).toString()).putString(KEY_LOCALE, next.locale).apply()
    }

    fun text(key: String): String? = texts[key]
}

/** Pure text rules, kept apart from Android so unit tests can check them. */
object TvTextFormat {
    private val androidPlaceholder = Regex("""%(\d+)\$([-#+ 0,(]*\d*(?:\.\d+)?[a-zA-Z])""")
    private val serverPlaceholder = Regex("""\{(\d+)\}""")

    /** strings.xml name `tv_setup_title` is the server key `tv.setup_title`. */
    fun keyOf(resourceName: String): String = "tv." + resourceName.removePrefix("tv_")

    /** The server's language tag as a locale; the TV's own where the server names none. */
    fun localeOf(tag: String?): Locale =
        tag?.takeIf { it.isNotBlank() }?.let(Locale::forLanguageTag)?.takeIf { it.language.isNotEmpty() } ?: Locale.getDefault()

    fun parse(json: JSONObject): Map<String, String> =
        json.keys().asSequence().associateWith { json.getString(it) }

    /**
     * Fills the server's `{0}`, `{1}` with the arguments. Each argument keeps the format its English fallback gives it (`%1$02d`
     * pads a number), so the server text needs only the plain index.
     */
    fun format(serverText: String, fallbackPattern: String, args: Array<out Any>): String {
        val specs = androidPlaceholder.findAll(fallbackPattern).associate { it.groupValues[1].toInt() - 1 to it.groupValues[2] }
        return serverPlaceholder.replace(serverText) { match ->
            val index = match.groupValues[1].toInt()
            val arg = args.getOrNull(index) ?: return@replace match.value
            specs[index]?.let { spec -> runCatching { String.format(TvTexts.locale, "%$spec", arg) }.getOrNull() } ?: arg.toString()
        }
    }
}

/** A TV text: the server's version when it has one, else the app's own. Use this instead of stringResource. */
@Composable
fun tvString(@StringRes id: Int, vararg args: Any): String {
    val resources = LocalContext.current.resources
    val server = TvTexts.text(TvTextFormat.keyOf(resources.getResourceEntryName(id)))
        ?: return stringResource(id, *args)
    return TvTextFormat.format(server, resources.getString(id), args)
}
