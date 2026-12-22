package de.juloc.jularr.tv.details

import androidx.compose.runtime.Immutable
import de.juloc.jularr.tv.TvCardMark
import de.juloc.jularr.tv.TvLanguages
import de.juloc.jularr.tv.request.TvRequest
import java.math.BigDecimal

internal enum class DetailsKind { MOVIE, SERIES }

/** What the head of the page shows; it is the first part to arrive. */
@Immutable
internal data class DetailsHead(
    val workId: Long,
    val title: String,
    val overview: String?,
    val backdropUrl: String?,
    val year: Int?,
    val rating: Double?,
    val runtimeMinutes: Int?,
    val kind: DetailsKind,
    /** What the work record says; the files themselves decide once seasons or editions are known. */
    val seemsAvailable: Boolean,
    val requestable: Boolean,
    val requested: Boolean,
    val remembered: Boolean,
)

@Immutable
internal data class DetailsEpisode(
    val id: Long,
    val season: Int,
    val number: BigDecimal,
    val title: String?,
    val imageUrl: String?,
    val runtimeMinutes: Int?,
    val mediaAssetId: Long?,
    val progress: Float?,
    val completed: Boolean,
) {
    val available: Boolean get() = mediaAssetId != null
}

@Immutable
internal data class DetailsSeason(val number: Int, val episodes: List<DetailsEpisode>)

/** One file of a film, for the "versions" menu and the choice of the best one. */
@Immutable
internal data class DetailsEdition(
    val assetId: Long,
    val height: Int?,
    val audio: List<String>,
    val subtitles: List<String>,
    val sizeBytes: Long,
)

@Immutable
internal data class DetailsPerson(val personId: Long, val name: String, val line: String?, val imageUrl: String?, val roleId: Int? = null)

@Immutable
internal data class DetailsRelated(val workId: Long, val title: String, val imageUrl: String?, val year: Int?, val available: Boolean)

@Immutable
internal data class DetailsLocale(val id: Long, val code: String, val name: String)

/** Where the viewer stopped in this title, from Continue Watching. */
@Immutable
internal data class DetailsResume(val assetId: Long, val season: String?, val episode: String?, val minutesLeft: Long?)

internal enum class DetailsError { Unauthorized, NotAllowed, Unreachable, Unavailable }

internal enum class DetailsRequestPhase { Idle, Sending, Sent, Failed }

/** What the main button does. [Request] asks for the title; the others say where a request stands. */
internal enum class DetailsMainAction { Play, Resume, Request, Requested, Searching, Downloading, LoadLanguage, Notify, None }

/** What playing means right now; null means the files are not known yet. */
internal sealed interface DetailsPlay {
    data class Movie(val assetId: Long, val resuming: Boolean) : DetailsPlay
    data class Episode(val episode: DetailsEpisode, val resuming: Boolean) : DetailsPlay
    data object Nothing : DetailsPlay
}

/** Everything the page is built from, in one state. A part that has not arrived is null or empty and fills in later. */
@Immutable
internal data class DetailsState(
    val head: DetailsHead? = null,
    val error: DetailsError? = null,
    val loading: Boolean = true,
    val seasons: List<DetailsSeason>? = null,
    val editions: List<DetailsEdition>? = null,
    val moreEditions: Boolean = false,
    val resume: DetailsResume? = null,
    val people: List<DetailsPerson> = emptyList(),
    val related: List<DetailsRelated> = emptyList(),
    val languages: TvLanguages? = null,
    val locales: List<DetailsLocale> = emptyList(),
    val chosenLocale: Long? = null,
    val chosenSeason: Int? = null,
    val request: DetailsRequestPhase = DetailsRequestPhase.Idle,
    /** The profile's request for this title, when the server has one. */
    val own: TvRequest? = null,
    /** "Load and play": start as soon as there are files, while the viewer is still here. */
    val playWhenReady: Boolean = false,
    val canRemember: Boolean = false,
    val canRequest: Boolean = false,
    val canPlay: Boolean = false,
    /** Derived from the parts above whenever one arrives; never loaded. */
    val play: DetailsPlay? = null,
    val mark: TvCardMark = TvCardMark.None,
)
