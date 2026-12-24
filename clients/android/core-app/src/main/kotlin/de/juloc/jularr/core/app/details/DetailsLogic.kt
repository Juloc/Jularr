package de.juloc.jularr.core.app.details

import de.juloc.jularr.core.app.media.CardMark
import de.juloc.jularr.core.app.media.LanguageCode
import de.juloc.jularr.core.app.media.Languages
import de.juloc.jularr.core.app.media.cardMark
import de.juloc.jularr.core.app.request.Request
import de.juloc.jularr.core.app.request.RequestKind
import de.juloc.jularr.core.app.request.requestMark

/** Regular seasons in order, specials (season 0) last: the order "next episode" is counted in. */
fun orderedEpisodes(seasons: List<DetailsSeason>): List<DetailsEpisode> =
    seasons.sortedWith(compareBy({ it.number == 0 }, { it.number })).flatMap { season -> season.episodes.sortedBy { it.number } }

/**
 * The episode "play" starts: the one in Continue Watching, else the first one not watched yet, else the first one there is.
 * Only episodes with a file count.
 */
fun episodeToPlay(seasons: List<DetailsSeason>, resumeAssetId: Long?): DetailsEpisode? {
    val there = orderedEpisodes(seasons).filter { it.available }
    return there.firstOrNull { resumeAssetId != null && it.mediaAssetId == resumeAssetId }
        ?: there.firstOrNull { !it.completed }
        ?: there.firstOrNull()
}

/** The file of a film "play" starts: the preferred audio language first, then the sharpest picture, then the biggest file. */
fun bestEdition(editions: List<DetailsEdition>, wanted: Languages?): DetailsEdition? = editions.maxWithOrNull(
    compareBy<DetailsEdition>(
        { wanted != null && it.audio.any { code -> LanguageCode.of(code) == wanted.audio } },
        { it.height ?: 0 },
        { it.sizeBytes },
    ),
)

fun playChoice(
    kind: DetailsKind,
    seasons: List<DetailsSeason>?,
    editions: List<DetailsEdition>?,
    resume: DetailsResume?,
    wanted: Languages?,
): PlayChoice? = when (kind) {
    DetailsKind.SERIES -> seasons?.let { known ->
        episodeToPlay(known, resume?.assetId)?.let { PlayChoice.Episode(it, resume != null && it.mediaAssetId == resume.assetId) }
            ?: PlayChoice.Nothing
    }
    DetailsKind.MOVIE -> editions?.let { known ->
        val resumed = resume?.takeIf { r -> known.any { it.assetId == r.assetId } }
        if (resumed != null) PlayChoice.Movie(resumed.assetId, true)
        else bestEdition(known, wanted)?.let { PlayChoice.Movie(it.assetId, false) } ?: PlayChoice.Nothing
    }
}

/**
 * What the main button does. With files it plays or resumes; without, the profile's request decides what it says, and with
 * none it asks for the title. Before the files are known the work record's guess decides, so the button does not jump.
 * A finished or rejected request without files is as if there were none.
 */
fun mainAction(
    play: PlayChoice?, seemsAvailable: Boolean, canPlay: Boolean, canRequest: Boolean, requested: Boolean, own: Request? = null,
): MainAction = when {
    play is PlayChoice.Movie || play is PlayChoice.Episode -> when {
        !canPlay -> MainAction.None
        play.isResume -> MainAction.Resume
        else -> MainAction.Play
    }
    own?.kind == RequestKind.Approval -> MainAction.Requested
    own?.kind == RequestKind.Searching -> MainAction.Searching
    own?.kind == RequestKind.Downloading -> MainAction.Downloading
    own?.kind == RequestKind.NotFound -> if (own.offered.isNotEmpty()) MainAction.LoadLanguage else MainAction.Notify
    play == null && seemsAvailable -> if (canPlay) MainAction.Play else MainAction.None
    requested && own == null -> MainAction.Requested
    canRequest -> MainAction.Request
    else -> MainAction.None
}

/** The request can be taken back while it is still on its way. */
fun canCancel(action: MainAction, own: Request?): Boolean =
    own != null && action in setOf(MainAction.Requested, MainAction.Searching, MainAction.Downloading)

/** The language the request goes out in: the viewer's pick, else the one that matches their audio language, else the first. */
fun requestLocale(locales: List<DetailsLocale>, chosen: Long?, wanted: Languages?): DetailsLocale? =
    locales.firstOrNull { it.id == chosen }
        ?: locales.firstOrNull { wanted != null && LanguageCode.of(it.code) == wanted.audio }
        ?: locales.firstOrNull()

/**
 * For asking from a card's menu: the language that needs no question, the only one or the one of the viewer's audio. Null
 * when the viewer has to choose, which happens on the title's page.
 */
fun oneTapLocale(locales: List<DetailsLocale>, wanted: Languages?): DetailsLocale? =
    locales.singleOrNull() ?: locales.firstOrNull { wanted != null && LanguageCode.of(it.code) == wanted.audio }

/** The season whose episodes show: the viewer's pick, else the season of the next episode, else the first regular one. */
fun shownSeason(seasons: List<DetailsSeason>, chosen: Int?, next: DetailsEpisode?): Int? =
    chosen?.takeIf { number -> seasons.any { it.number == number } }
        ?: next?.season?.takeIf { number -> seasons.any { it.number == number } }
        ?: seasons.firstOrNull { it.number > 0 }?.number
        ?: seasons.firstOrNull()?.number

/** Whether the title is in the library, as far as is known. */
fun hasFiles(head: DetailsHead, play: PlayChoice?): Boolean = when (play) {
    null -> head.seemsAvailable
    PlayChoice.Nothing -> false
    else -> true
}

/**
 * The mark beside the facts: the download arrow while nothing was asked for, the crossed flag when nothing was found in the
 * searched language, nothing while a request runs, else the language the files earn.
 */
fun detailsMark(
    available: Boolean, own: Request?, editions: List<DetailsEdition>?, seasons: List<DetailsSeason>?, wanted: Languages?,
): CardMark {
    if (!available) {
        return when (own?.kind) {
            null, RequestKind.Rejected, RequestKind.Done -> CardMark.Download
            RequestKind.NotFound -> requestMark(own)
            else -> CardMark.None
        }
    }
    val files = editions.orEmpty()
    return cardMark(true, files.flatMap { it.audio }, files.flatMap { it.subtitles }, wanted)
}

/** The height of the sharpest file, when it is a 4K one. */
fun is4k(editions: List<DetailsEdition>?): Boolean = editions.orEmpty().any { (it.height ?: 0) >= 2000 }

/** How many regular seasons there are. */
fun regularSeasons(seasons: List<DetailsSeason>?): Int = seasons.orEmpty().count { it.number > 0 }
