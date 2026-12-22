package de.juloc.jularr.tv.request

import de.juloc.jularr.tv.TvCardMark
import de.juloc.jularr.tv.TvLanguage
import de.juloc.jularr.tv.home.HomeCard
import de.juloc.jularr.tv.home.HomeData
import de.juloc.jularr.tv.home.HomeTarget
import de.juloc.jularr.tv.home.workId

/** The mark a poster with a request carries. */
internal fun requestMark(request: TvRequest): TvCardMark = when (request.kind) {
    TvRequestKind.Approval -> TvCardMark.Requested
    TvRequestKind.Searching -> TvCardMark.Searching
    TvRequestKind.Downloading -> TvCardMark.Downloading(request.percent)
    TvRequestKind.Done -> TvCardMark.Ready
    TvRequestKind.NotFound -> TvCardMark.Missing(TvLanguage.code(request.language))
    TvRequestKind.Rejected -> TvCardMark.Download
}

/** A title that is not here shows its request wherever it stands, not only in the Requested row. */
internal fun HomeCard.withRequest(requested: List<HomeCard>): HomeCard {
    val id = (target as? HomeTarget.Work)?.workId ?: return this
    val known = requested.firstOrNull { it.target.workId() == id } ?: return this
    return if (inLibrary) this else copy(request = known.request, mark = known.mark)
}

internal fun HomeData.withRequests(): HomeData = if (requested.isEmpty()) this else copy(
    library = library.map { it.withRequest(requested) },
    feeds = feeds.map { feed -> feed.copy(cards = feed.cards.map { it.withRequest(requested) }) },
    taste = taste.map { shelf -> shelf.copy(cards = shelf.cards.map { it.withRequest(requested) }) },
)
