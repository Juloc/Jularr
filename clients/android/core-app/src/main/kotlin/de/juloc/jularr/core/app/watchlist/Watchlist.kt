package de.juloc.jularr.core.app.watchlist

import de.juloc.jularr.core.api.catalog.TvCatalogV1Client
import de.juloc.jularr.core.api.catalog.TvWorkCardV1
import de.juloc.jularr.core.app.grid.TitlePage
import de.juloc.jularr.core.app.grid.marked
import de.juloc.jularr.core.app.grid.wantedLanguages
import de.juloc.jularr.core.app.home.HomeCard
import de.juloc.jularr.core.app.home.libraryCard
import de.juloc.jularr.core.app.home.withRequest
import de.juloc.jularr.core.app.library.videoFilters
import de.juloc.jularr.core.app.media.Answer
import de.juloc.jularr.core.app.media.ContentFilter
import de.juloc.jularr.core.app.media.Languages
import de.juloc.jularr.core.app.media.LoadError
import de.juloc.jularr.core.app.media.Rights
import de.juloc.jularr.core.app.media.ask

private const val PAGE_SIZE = 70

/** MediaStateType.Available on the server. */
private const val MEDIA_STATE_AVAILABLE = 3

enum class WatchlistView { ALL, HERE, MISSING, REQUESTED }

/** On the list does not mean it is there. */
fun isHere(card: TvWorkCardV1): Boolean = card.availableUnits > 0 || card.mediaStateTypeId == MEDIA_STATE_AVAILABLE

fun watchlistCard(card: TvWorkCardV1): HomeCard? = libraryCard(card)?.copy(inLibrary = isHere(card))

/**
 * What a view shows. A title the viewer just took off ([remembered] false) leaves at once, and comes back when the server
 * does not confirm it. [requested] are the profile's requests as cards.
 */
fun watchlistShown(
    view: WatchlistView,
    cards: List<HomeCard>,
    requested: List<HomeCard>,
    remembered: Map<Long, Boolean>,
): List<HomeCard> {
    if (view == WatchlistView.REQUESTED) return requested
    val listed = cards.filter { remembered[it.workId] != false }.map { it.withRequest(requested) }
    return when (view) {
        WatchlistView.HERE -> listed.filter { it.inLibrary }
        WatchlistView.MISSING -> listed.filterNot { it.inLibrary }
        else -> listed
    }
}

class WatchlistRepository(
    private val api: TvCatalogV1Client,
    private val rights: () -> Rights,
    private val languages: suspend () -> Languages,
) {
    suspend fun page(page: Int): Answer<TitlePage> {
        if (!rights().canRead) return Answer.Failed(LoadError.NotAllowed)
        return ask {
            val rows = api.watchlistFiltered(page, PAGE_SIZE, videoFilters(ContentFilter.ALL)).items
            val wanted = wantedLanguages(languages)
            TitlePage(rows.mapNotNull(::watchlistCard).map { it.marked(wanted) }, rows.size == PAGE_SIZE)
        }
    }
}
