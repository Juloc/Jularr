package de.juloc.jularr.core.app.details

import de.juloc.jularr.core.app.media.Languages
import de.juloc.jularr.core.app.media.LoadError
import de.juloc.jularr.core.app.request.Request

/** One piece of the page as it arrives. Everything but the head is an extra: when it fails, the page stays as it is. */
sealed interface DetailsPart {
    data class Head(val head: DetailsHead) : DetailsPart
    data class Seasons(val seasons: List<DetailsSeason>) : DetailsPart
    data class Editions(val editions: List<DetailsEdition>) : DetailsPart
    data class Resume(val resume: DetailsResume?) : DetailsPart
    data class People(val people: List<DetailsPerson>) : DetailsPart
    data object PeopleFailed : DetailsPart
    data class Related(val related: List<DetailsRelated>) : DetailsPart
    data class Locales(val locales: List<DetailsLocale>) : DetailsPart
    data class SetLanguages(val languages: Languages) : DetailsPart
    data class Own(val request: Request?) : DetailsPart
    data class HeadFailed(val error: LoadError) : DetailsPart
}

/** Folds one arrived part into the state; what is on screen is replaced only by newer facts about the same thing. */
fun DetailsState.with(part: DetailsPart): DetailsState = when (part) {
    is DetailsPart.Head -> copy(head = part.head, error = null, loading = false)
    is DetailsPart.Seasons -> copy(seasons = part.seasons)
    is DetailsPart.Editions -> copy(editions = part.editions)
    is DetailsPart.Resume -> copy(resume = part.resume)
    is DetailsPart.People -> copy(people = part.people, peopleFailed = false)
    // Known people stay.
    DetailsPart.PeopleFailed -> if (people == null) copy(peopleFailed = true) else this
    is DetailsPart.Related -> copy(related = part.related)
    is DetailsPart.Locales -> copy(locales = part.locales)
    is DetailsPart.SetLanguages -> copy(languages = part.languages)
    is DetailsPart.Own -> copy(own = part.request)
    is DetailsPart.HeadFailed -> if (head == null) copy(error = part.error, loading = false) else this
}.derived()

/** The things the page reads again and again, worked out once per change instead of once per frame. */
private fun DetailsState.derived(): DetailsState {
    val shown = head ?: return this
    val target = playChoice(shown.kind, seasons, editions, resume, languages)
    return copy(play = target, mark = detailsMark(hasFiles(shown, target), own, editions, seasons, languages))
}

val DetailsState.action: MainAction
    get() {
        val shown = head ?: return MainAction.None
        return mainAction(play, shown.seemsAvailable, canPlay, canRequest && shown.requestable, shown.requested, own)
    }
