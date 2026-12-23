package de.juloc.jularr.core.app.details

import de.juloc.jularr.core.app.media.CardMark
import de.juloc.jularr.core.app.media.Languages
import de.juloc.jularr.core.app.media.LoadError
import de.juloc.jularr.core.app.request.Request
import java.math.BigDecimal

enum class DetailsKind { MOVIE, SERIES }

/** What the head of the page shows; it is the first part to arrive. */
data class DetailsHead(
    val workId: Long,
    val title: String,
    val overview: String?,
    val backdropUrl: String?,
    val posterUrl: String?,
    val year: Int?,
    val rating: Double?,
    val kind: DetailsKind,
    val anime: Boolean,
    /** What the work record says; the files themselves decide once seasons or editions are known. */
    val seemsAvailable: Boolean,
    val requestable: Boolean,
    val requested: Boolean,
    val remembered: Boolean,
)

data class DetailsEpisode(
    val id: Long,
    val season: Int,
    val number: BigDecimal,
    val title: String?,
    val imageUrl: String?,
    val runtimeMinutes: Int?,
    val mediaAssetId: Long?,
    val progress: Float?,
    val minutesLeft: Long?,
    val completed: Boolean,
) {
    val available: Boolean get() = mediaAssetId != null
}

data class DetailsSeason(val number: Int, val episodes: List<DetailsEpisode>) {
    /** Not one episode of it has a file. */
    val missing: Boolean get() = episodes.none { it.available }
}

/** One file of a film, for the versions sheet and the choice of the best one. */
data class DetailsEdition(val assetId: Long, val height: Int?, val audio: List<String>, val subtitles: List<String>, val sizeBytes: Long)

data class DetailsPerson(val personId: Long, val name: String, val line: String?, val imageUrl: String?, val roleId: Int)

data class DetailsRelated(val workId: Long, val title: String, val imageUrl: String?, val available: Boolean)

data class DetailsLocale(val id: Long, val code: String, val name: String)

/** Where the viewer stopped in this title, from Continue Watching. */
data class DetailsResume(val assetId: Long, val season: String?, val episode: String?, val minutesLeft: Long?)

/** What the main button does. */
enum class MainAction { Play, Resume, Request, Requested, Searching, Downloading, LoadLanguage, Notify, None }

/** What playing means right now; null means the files are not known yet. */
sealed interface PlayChoice {
    data class Movie(val assetId: Long, val resuming: Boolean) : PlayChoice
    data class Episode(val episode: DetailsEpisode, val resuming: Boolean) : PlayChoice
    data object Nothing : PlayChoice

    val asset: Long?
        get() = when (this) {
            is Movie -> assetId
            is Episode -> episode.mediaAssetId
            Nothing -> null
        }

    val isResume: Boolean get() = (this as? Movie)?.resuming == true || (this as? Episode)?.resuming == true
}

/** Everything the page is built from, in one state. A part that has not arrived is null or empty and fills in later. */
data class DetailsState(
    val head: DetailsHead? = null,
    val error: LoadError? = null,
    val loading: Boolean = true,
    val seasons: List<DetailsSeason>? = null,
    val editions: List<DetailsEdition>? = null,
    val resume: DetailsResume? = null,
    /** Null while they are on their way, or after they could not be loaded ([peopleFailed]). */
    val people: List<DetailsPerson>? = null,
    val peopleFailed: Boolean = false,
    val related: List<DetailsRelated> = emptyList(),
    val languages: Languages? = null,
    val locales: List<DetailsLocale> = emptyList(),
    val chosenLocale: Long? = null,
    val chosenSeason: Int? = null,
    /** The profile's request for this title, when the server has one. */
    val own: Request? = null,
    /** A change to the request is on its way. */
    val sending: Boolean = false,
    /** "Load and play": start as soon as there are files, while the viewer is still here. */
    val playWhenReady: Boolean = false,
    val canRemember: Boolean = false,
    val canRequest: Boolean = false,
    val canPlay: Boolean = false,
    /** Derived from the parts above whenever one arrives; never loaded. */
    val play: PlayChoice? = null,
    val mark: CardMark = CardMark.None,
)
