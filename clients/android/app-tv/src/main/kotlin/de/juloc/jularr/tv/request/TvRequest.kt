package de.juloc.jularr.tv.request

import androidx.compose.runtime.Immutable
import de.juloc.jularr.core.api.catalog.TvRequestStateV1
import de.juloc.jularr.tv.TvLanguage
import de.juloc.jularr.tv.TvTexts
import java.util.Locale

/** What a viewer is told about their request; the server's numbers in one place. */
internal enum class TvRequestKind(val id: Int) {
    Approval(1), Searching(2), Downloading(3), Done(4), NotFound(5), Rejected(6);

    companion object {
        fun of(id: Int): TvRequestKind? = entries.firstOrNull { it.id == id }
    }
}

@Immutable
internal data class TvRequest(
    val id: Long,
    val kind: TvRequestKind,
    val percent: Int = 0,
    /** Two letters of the language searched. */
    val language: String = "",
    /** Two letters each: the other languages the title is there in, when nothing was found in [language]. */
    val found: List<String> = emptyList(),
    val keptSearching: Boolean = false,
) {
    /** Something still moves on the server: only then is it worth asking again. */
    val inProgress: Boolean get() = kind == TvRequestKind.Searching || kind == TvRequestKind.Downloading

    /** The languages offered to load instead: none that is the one searched, at most two. */
    val offered: List<String>
        get() = if (kind != TvRequestKind.NotFound) emptyList() else found.map(TvLanguage::code)
            .filter { it.isNotBlank() && it != TvLanguage.code(language) }.distinct().take(OFFERED)

    private companion object {
        const val OFFERED = 2
    }
}

/** Null for a state this app does not know. */
internal fun TvRequestStateV1.toRequest(): TvRequest? = TvRequestKind.of(requestStateTypeId)?.let { kind ->
    TvRequest(id, kind, (progressPercent ?: 0).coerceIn(0, 100), searchLanguage, foundLanguages, isKeptSearching)
}

/** "Englisch" for "en", in the TV's language. */
internal fun languageName(code: String): String =
    Locale(code).getDisplayLanguage(TvTexts.locale).ifBlank { code.uppercase() }

/** How often a running request is asked about. */
internal const val REQUEST_POLL_MS = 5_000L
