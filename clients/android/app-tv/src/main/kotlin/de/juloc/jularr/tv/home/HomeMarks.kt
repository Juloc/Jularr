package de.juloc.jularr.tv.home

import de.juloc.jularr.tv.tvCardMark

/**
 * Gives every card its mark. Discover cards carry no languages: they take them from the library card of the same work,
 * when that one is known; otherwise a title in the library has no mark.
 */
internal fun HomeData.withMarks(): HomeData {
    val marked = marker()
    return copy(
        library = library.map(marked),
        continueItems = continueItems.map(marked),
        feeds = feeds.map { feed -> feed.copy(cards = feed.cards.map(marked)) },
        taste = taste.map { shelf -> shelf.copy(cards = shelf.cards.map(marked)) },
    )
}

/** The function that marks one card; the hero uses it to follow a late answer about the viewer's languages. */
internal fun HomeData.marker(): (HomeCard) -> HomeCard {
    val known = library.mapNotNull { card -> workOf(card)?.let { it to card } }.toMap()
    return fun(card: HomeCard): HomeCard {
        val bare = card.audioLanguages.isEmpty() && card.subtitleLanguages.isEmpty()
        val source = if (bare) workOf(card)?.let(known::get) ?: card else card
        return card.copy(
            audioLanguages = source.audioLanguages,
            subtitleLanguages = source.subtitleLanguages,
            mark = tvCardMark(card.inLibrary, source.audioLanguages, source.subtitleLanguages, languages),
        )
    }
}

private fun workOf(card: HomeCard): Long? = when (val target = card.target) {
    is HomeTarget.Work -> target.workId
    is HomeTarget.Resume -> target.workId
}
