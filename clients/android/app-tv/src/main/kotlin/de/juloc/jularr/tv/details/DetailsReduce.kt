package de.juloc.jularr.tv.details

/** Folds one arrived part into the state; what is already on screen is replaced only by newer facts about the same thing. */
internal fun DetailsState.with(part: DetailsPart): DetailsState = when (part) {
    DetailsPart.Opened, DetailsPart.Requested -> this
    is DetailsPart.Head -> copy(head = part.head, error = null, loading = false)
    is DetailsPart.Seasons -> copy(seasons = part.seasons)
    is DetailsPart.Editions -> copy(editions = part.editions, moreEditions = part.more)
    is DetailsPart.Resume -> copy(resume = part.resume)
    is DetailsPart.People -> copy(people = part.people)
    is DetailsPart.Related -> copy(related = part.related)
    is DetailsPart.Locales -> copy(locales = part.locales)
    is DetailsPart.Languages -> copy(languages = part.languages)
    is DetailsPart.State -> copy(own = part.request)
    DetailsPart.Withdrawn -> copy(own = null, request = DetailsRequestPhase.Idle, head = head?.copy(requested = false))
    is DetailsPart.Remembered -> copy(head = head?.copy(remembered = part.remembered))
    is DetailsPart.Failed -> when {
        part.source == DetailsPart.Source.Request -> copy(request = DetailsRequestPhase.Failed)
        part.source.essential && head == null -> copy(error = part.error, loading = false)
        else -> this
    }
}.derived()

/** The things the page reads again and again, worked out once per change instead of once per frame. */
private fun DetailsState.derived(): DetailsState {
    val shown = head ?: return this
    val target = playTarget(shown.kind, seasons, editions, resume, languages)
    return copy(play = target, mark = detailsMark(hasFiles(shown, target), editions, languages))
}

internal val DetailsState.requested: Boolean get() = request == DetailsRequestPhase.Sent || head?.requested == true

internal val DetailsState.action: DetailsMainAction
    get() {
        val shown = head ?: return DetailsMainAction.None
        return mainAction(play, shown.seemsAvailable, canPlay, canRequest && shown.requestable, requested, own)
    }
