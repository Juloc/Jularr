package de.juloc.jularr.tv.details

import de.juloc.jularr.tv.TvCardMark
import de.juloc.jularr.tv.TvLanguage
import de.juloc.jularr.tv.TvLanguages
import de.juloc.jularr.tv.request.TvRequest
import de.juloc.jularr.tv.request.TvRequestKind
import de.juloc.jularr.tv.tvCardMark

/** Regular seasons in order, specials (season 0) last: the order "next episode" is counted in. */
internal fun orderedEpisodes(seasons: List<DetailsSeason>): List<DetailsEpisode> =
    seasons.sortedWith(compareBy({ it.number == 0 }, { it.number }))
        .flatMap { season -> season.episodes.sortedBy { it.number } }

/**
 * The episode "play" starts: the one in Continue Watching, else the first one not watched yet, else the first one there is.
 * Only episodes with a file count.
 */
internal fun episodeToPlay(seasons: List<DetailsSeason>, resumeAssetId: Long?): DetailsEpisode? {
    val there = orderedEpisodes(seasons).filter { it.available }
    return there.firstOrNull { resumeAssetId != null && it.mediaAssetId == resumeAssetId }
        ?: there.firstOrNull { !it.completed }
        ?: there.firstOrNull()
}

/** The file of a film "play" starts: the preferred audio language first, then the sharpest picture, then the biggest file. */
internal fun bestEdition(editions: List<DetailsEdition>, wanted: TvLanguages?): DetailsEdition? =
    editions.maxWithOrNull(
        compareBy<DetailsEdition>(
            { wanted != null && it.audio.any { code -> TvLanguage.code(code) == wanted.audio } },
            { it.height ?: 0 },
            { it.sizeBytes },
        ),
    )

internal fun playTarget(
    kind: DetailsKind,
    seasons: List<DetailsSeason>?,
    editions: List<DetailsEdition>?,
    resume: DetailsResume?,
    wanted: TvLanguages?,
): DetailsPlay? = when (kind) {
    DetailsKind.SERIES -> seasons?.let { known ->
        episodeToPlay(known, resume?.assetId)?.let { DetailsPlay.Episode(it, resume != null && it.mediaAssetId == resume.assetId) }
            ?: DetailsPlay.Nothing
    }
    DetailsKind.MOVIE -> editions?.let { known ->
        val resumed = resume?.takeIf { r -> known.any { it.assetId == r.assetId } }
        when {
            resumed != null -> DetailsPlay.Movie(resumed.assetId, true)
            else -> bestEdition(known, wanted)?.let { DetailsPlay.Movie(it.assetId, false) } ?: DetailsPlay.Nothing
        }
    }
}

/**
 * What the main button does. With files it plays or resumes; without, the profile's request decides what it says, and with
 * none it asks for the title. Before the files are known the work record's guess decides, so the button does not jump.
 * A finished or rejected request without files is as if there were none.
 */
internal fun mainAction(
    play: DetailsPlay?, seemsAvailable: Boolean, canPlay: Boolean, canRequest: Boolean, requested: Boolean, own: TvRequest? = null,
): DetailsMainAction = when {
    play is DetailsPlay.Movie || play is DetailsPlay.Episode -> when {
        !canPlay -> DetailsMainAction.None
        (play as? DetailsPlay.Movie)?.resuming == true || (play as? DetailsPlay.Episode)?.resuming == true -> DetailsMainAction.Resume
        else -> DetailsMainAction.Play
    }
    own?.kind == TvRequestKind.Approval -> DetailsMainAction.Requested
    own?.kind == TvRequestKind.Searching -> DetailsMainAction.Searching
    own?.kind == TvRequestKind.Downloading -> DetailsMainAction.Downloading
    own?.kind == TvRequestKind.NotFound -> if (own.offered.isNotEmpty()) DetailsMainAction.LoadLanguage else DetailsMainAction.Notify
    play == null && seemsAvailable -> if (canPlay) DetailsMainAction.Play else DetailsMainAction.None
    requested && own == null -> DetailsMainAction.Requested
    canRequest -> DetailsMainAction.Request
    else -> DetailsMainAction.None
}

/** The request can be taken back while it is still on its way. */
internal fun canCancel(action: DetailsMainAction, own: TvRequest?): Boolean = own != null &&
    action in setOf(DetailsMainAction.Requested, DetailsMainAction.Searching, DetailsMainAction.Downloading)

/** The language the request goes out in: the viewer's pick, else the one that matches their audio language, else the first. */
internal fun requestLocale(locales: List<DetailsLocale>, chosen: Long?, wanted: TvLanguages?): DetailsLocale? =
    locales.firstOrNull { it.id == chosen }
        ?: locales.firstOrNull { wanted != null && TvLanguage.code(it.code) == wanted.audio }
        ?: locales.firstOrNull()

/** The season whose episodes show: the viewer's pick, else the season of the next episode, else the first regular one. */
internal fun shownSeason(seasons: List<DetailsSeason>, chosen: Int?, next: DetailsEpisode?): Int? =
    chosen?.takeIf { number -> seasons.any { it.number == number } }
        ?: next?.season?.takeIf { number -> seasons.any { it.number == number } }
        ?: seasons.firstOrNull { it.number > 0 }?.number
        ?: seasons.firstOrNull()?.number

/** Not in the library: the download arrow; a film in the library carries the language mark its files earn. */
internal fun detailsMark(available: Boolean, editions: List<DetailsEdition>?, wanted: TvLanguages?): TvCardMark {
    if (!available) return TvCardMark.Download
    val files = editions ?: return TvCardMark.None
    return tvCardMark(true, files.flatMap { it.audio }, files.flatMap { it.subtitles }, wanted)
}

/** Whether the title is in the library, as far as is known. */
internal fun hasFiles(head: DetailsHead, play: DetailsPlay?): Boolean = when (play) {
    null -> head.seemsAvailable
    DetailsPlay.Nothing -> false
    else -> true
}

/** Long titles get a smaller size so two lines are enough. */
internal fun titleSizeSp(title: String): Int = when {
    title.length <= 40 -> 39
    title.length <= 60 -> 32
    else -> 26
}
