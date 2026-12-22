package de.juloc.jularr.core.app.media

import de.juloc.jularr.core.api.catalog.TvCatalogV1Client
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update

/** Which titles are on the watchlist, as far as known, shared by every page of the account. */
class Watchlist(private val api: TvCatalogV1Client) {
    private val known = MutableStateFlow<Map<Long, Boolean>>(emptyMap())
    val state: StateFlow<Map<Long, Boolean>> = known.asStateFlow()

    /** What a loaded title said about itself. */
    fun note(workId: Long, remembered: Boolean) = known.update { it + (workId to remembered) }

    /** Asks only when nothing is known yet. */
    suspend fun load(workId: Long) {
        if (known.value.containsKey(workId)) return
        ask { api.work(workId).isWatchlisted }.valueOrNull()?.let { note(workId, it) }
    }

    /** Shows the new state at once and puts the old one back when the server does not confirm it; false then. */
    suspend fun toggle(workId: Long): Boolean {
        load(workId)
        val before = known.value[workId] ?: return false
        note(workId, !before)
        val done = ask { check(api.setWatchlisted(workId, !before)) }
        if (done is Answer.Failed) note(workId, before)
        return done is Answer.Ok
    }
}
