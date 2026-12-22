package de.juloc.jularr.core.app.texts

import org.json.JSONObject
import java.util.Locale

/** Pure text rules, kept apart from Android so unit tests can check them. */
object TextFormat {
    private val androidPlaceholder = Regex("""%(\d+)\$([-#+ 0,(]*\d*(?:\.\d+)?[a-zA-Z])""")
    private val serverPlaceholder = Regex("""\{(\d+)\}""")

    /** strings.xml name `mobile_connect_title` is the server key `mobile.connect_title`. */
    fun keyOf(resourceName: String): String = "mobile." + resourceName.removePrefix("mobile_")

    /** The server's language tag as a locale; the phone's own where the server names none. */
    fun localeOf(tag: String?): Locale =
        tag?.takeIf { it.isNotBlank() }?.let(Locale::forLanguageTag)?.takeIf { it.language.isNotEmpty() } ?: Locale.getDefault()

    fun parse(json: JSONObject): Map<String, String> = json.keys().asSequence().associateWith { json.getString(it) }

    /**
     * Fills the server's `{0}`, `{1}` with the arguments. Each argument keeps the format its English fallback gives it
     * (`%1$02d` pads a number), so the server text needs only the plain index.
     */
    fun format(serverText: String, fallbackPattern: String, args: Array<out Any>, locale: Locale): String {
        val specs = androidPlaceholder.findAll(fallbackPattern).associate { it.groupValues[1].toInt() - 1 to it.groupValues[2] }
        return serverPlaceholder.replace(serverText) { match ->
            val index = match.groupValues[1].toInt()
            val arg = args.getOrNull(index) ?: return@replace match.value
            specs[index]?.let { spec -> runCatching { String.format(locale, "%$spec", arg) }.getOrNull() } ?: arg.toString()
        }
    }
}
