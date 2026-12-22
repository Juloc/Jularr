package de.juloc.jularr.core.app.home

import de.juloc.jularr.core.app.media.cardMark
import de.juloc.jularr.core.app.request.requestMark

/**
 * Gives every card its mark. Discover cards carry no languages: they take them from the library card of the same work,
 * when that one is known; otherwise a title in the library has no mark. A title that is not here shows its request.
 */
fun HomeData.withMarks(): HomeData {
    val marked = marker()
    val all = { card: HomeCard -> marked(card).withRequest(requested) }
    return copy(
        library = library.map(all),
        continueItems = continueItems.map(marked),
        feeds = feeds.map { feed -> feed.copy(cards = feed.cards.map(all)) },
        taste = taste.map { shelf -> shelf.copy(cards = shelf.cards.map(all)) },
    )
}

/** The function that marks one card. */
fun HomeData.marker(): (HomeCard) -> HomeCard {
    val known = library.associateBy { it.workId }
    return fun(card: HomeCard): HomeCard {
        if (card.request != null) return card.copy(mark = requestMark(card.request))
        val bare = card.audioLanguages.isEmpty() && card.subtitleLanguages.isEmpty()
        val source = if (bare) known[card.workId] ?: card else card
        return card.copy(
            audioLanguages = source.audioLanguages,
            subtitleLanguages = source.subtitleLanguages,
            mark = cardMark(card.inLibrary, source.audioLanguages, source.subtitleLanguages, languages),
        )
    }
}

fun HomeCard.withRequest(requested: List<HomeCard>): HomeCard {
    if (inLibrary) return this
    val known = requested.firstOrNull { it.workId == workId } ?: return this
    return copy(request = known.request, mark = known.mark)
}
