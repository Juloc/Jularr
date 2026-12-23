package de.juloc.jularr.core.app.media

import de.juloc.jularr.core.api.catalog.TvCatalogV1Client
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch

/** What a card's own list already said about its title; null where it did not say. */
data class CoverFact(val workId: Long, val units: CoverUnits? = null, val watchlisted: Boolean? = null)

/** The server takes 500, but so many long ids no longer fit its longest request line. */
private const val MAX_PER_CALL = 200

/**
 * What the covers on screen need to know, shared by every page of the account and remembered while it is in use. A page tells
 * which titles it shows; only those not yet known are asked for, in the background. Favourites go into [watchlist].
 * Use on one thread.
 */
class CoverFacts(private val api: TvCatalogV1Client, private val watchlist: Watchlist, private val scope: CoroutineScope) {
    private val known = MutableStateFlow<Map<Long, CoverUnits>>(emptyMap())
    val units: StateFlow<Map<Long, CoverUnits>> = known.asStateFlow()

    private val seen = LinkedHashSet<Long>()
    private val asked = HashSet<Long>()

    fun see(titles: List<CoverFact>) {
        titles.forEach { title ->
            seen += title.workId
            title.watchlisted?.let { watchlist.learn(title.workId, it) }
        }
        fetch(titles.filter { it.units == null || it.watchlisted == null }.map { it.workId }.filterNot { it in asked })
    }

    /** Everything shown so far is asked again (pull to refresh); what is known stays until the answer is there. */
    fun refresh() = fetch(seen.toList())

    /** The same for titles something just changed, such as a request. */
    fun refresh(workIds: Collection<Long>) = fetch(workIds.filter { it in seen })

    private fun fetch(workIds: List<Long>) {
        val ids = workIds.filter { it > 0 }.distinct()
        if (ids.isEmpty()) return
        asked += ids
        scope.launch {
            ids.chunked(MAX_PER_CALL).forEach { part ->
                val since = watchlist.stamp()
                when (val answer = ask { api.libraryStates(part) }) {
                    // The next page that shows them asks again.
                    is Answer.Failed -> asked -= part.toSet()
                    is Answer.Ok -> {
                        known.update { before ->
                            before + answer.value.associate {
                                it.id to CoverUnits(it.availabilityStateId, it.availableUnits, it.monitoredUnits)
                            }
                        }
                        answer.value.forEach { state -> state.isWatchlisted?.let { watchlist.noteSince(state.id, it, since) } }
                    }
                }
            }
        }
    }
}
