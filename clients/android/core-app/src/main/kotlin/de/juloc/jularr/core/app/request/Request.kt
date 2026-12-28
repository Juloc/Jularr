package de.juloc.jularr.core.app.request

import de.juloc.jularr.core.api.catalog.TvRequestStateV1
import de.juloc.jularr.core.app.media.CardMark
import de.juloc.jularr.core.app.media.LanguageCode
import de.juloc.jularr.core.app.media.TitleFormat

/** What a viewer is told about their request; the server's numbers in one place. */
enum class RequestKind(val id: Int) {
    Approval(1), Searching(2), Downloading(3), Done(4), NotFound(5), Rejected(6);

    companion object {
        fun of(id: Int): RequestKind? = entries.firstOrNull { it.id == id }
    }
}

/** Why a request waits, when the server can tell. */
enum class BlockedReason(val key: String) {
    SearchPaused("search_paused"),
    StorageFull("storage_full"),
    StorageUnavailable("storage_unavailable"),
    SourcesUnavailable("sources_unavailable");

    companion object {
        /** A reason this app does not know counts as none. */
        fun of(key: String?): BlockedReason? = entries.firstOrNull { it.key == key }
    }
}

data class Request(
    val id: Long,
    val kind: RequestKind,
    val percent: Int = 0,
    /** Two letters of the language searched. */
    val language: String = "",
    /** The other languages the title is there in, when nothing was found in [language]. */
    val found: List<String> = emptyList(),
    val keptSearching: Boolean = false,
    val blocked: BlockedReason? = null,
) {
    /** Something still moves on the server: only then is it worth asking again. */
    val inProgress: Boolean get() = kind == RequestKind.Searching || kind == RequestKind.Downloading

    /** The languages offered to load instead: none that is the one searched, at most two. */
    val offered: List<String>
        get() = if (kind != RequestKind.NotFound) emptyList() else found.map(LanguageCode::of)
            .filter { it.isNotBlank() && it != LanguageCode.of(language) }.distinct().take(OFFERED)

    private companion object {
        const val OFFERED = 2
    }
}

/** A title the profile asked for, with what the row on Home shows of it. */
data class RequestedTitle(val workId: Long, val title: String, val imageUrl: String?, val format: TitleFormat, val request: Request)

/** Null for a state this app does not know. */
fun TvRequestStateV1.toRequest(): Request? = RequestKind.of(requestStateTypeId)?.let { kind ->
    Request(
        id, kind, (progressPercent ?: 0).coerceIn(0, 100), searchLanguage, foundLanguages, isKeptSearching,
        BlockedReason.of(blockedReasonKey),
    )
}

/** The mark a poster with a request carries. */
fun requestMark(request: Request): CardMark = when (request.kind) {
    RequestKind.Approval -> CardMark.Requested
    RequestKind.Searching -> CardMark.Searching
    RequestKind.Downloading -> CardMark.Downloading(request.percent)
    RequestKind.Done -> CardMark.Ready
    RequestKind.NotFound -> CardMark.Missing(LanguageCode.of(request.language))
    RequestKind.Rejected -> CardMark.Download
}

/** How often a running request is asked about. */
const val REQUEST_POLL_MS = 5_000L
