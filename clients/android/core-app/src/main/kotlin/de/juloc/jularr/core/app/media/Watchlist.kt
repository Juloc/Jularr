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

    private var changes = 0L
    private val changedAt = HashMap<Long, Long>()

    /** What a loaded title said about itself. */
    fun note(workId: Long, remembered: Boolean) {
        changedAt[workId] = ++changes
        known.update { it + (workId to remembered) }
    }

    /** What a list said, which may be older than what is known. */
    fun learn(workId: Long, remembered: Boolean) {
        if (!known.value.containsKey(workId)) note(workId, remembered)
    }

    /** Taken before a question whose answer goes to [noteSince]. */
    fun stamp(): Long = changes

    /** An answer asked at [since]: it does not undo what changed after that, such as a tap on the heart. */
    fun noteSince(workId: Long, remembered: Boolean, since: Long) {
        if ((changedAt[workId] ?: 0L) <= since) note(workId, remembered)
    }

    /** Asks only when nothing is known yet. */
    suspend fun load(workId: Long) {
        if (known.value.containsKey(workId)) return
        ask { api.work(workId).isWatchlisted }.valueOrNull()?.let { note(workId, it) }
    }

    /** Shows the new state at once and puts the old one back when the server does not confirm it; false then. */
    suspend fun toggle(workId: Long): Boolean {
        load(workId)
        val before = known.value[workId] ?: return false
        return send(workId, !before, before)
    }

    /** A tap on a heart: at once. A title nothing is known about is only ever added, never removed. */
    suspend fun tap(workId: Long): Boolean {
        val before = known.value[workId]
        return send(workId, before != true, before)
    }

    private suspend fun send(workId: Long, value: Boolean, before: Boolean?): Boolean {
        note(workId, value)
        val done = ask { check(api.setWatchlisted(workId, value)) }
        if (done is Answer.Failed) {
            if (before != null) note(workId, before) else {
                changedAt[workId] = ++changes
                known.update { it - workId }
            }
        }
        return done is Answer.Ok
    }
}
