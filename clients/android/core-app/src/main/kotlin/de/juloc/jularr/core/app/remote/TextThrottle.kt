package de.juloc.jularr.core.app.remote

import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch

const val TEXT_INTERVAL_MS = 150L

/** Passes on the whole field while typing: only the newest text, at most one every [intervalMs]. */
class TextThrottle(
    private val scope: CoroutineScope,
    private val now: () -> Long,
    private val intervalMs: Long = TEXT_INTERVAL_MS,
    private val emit: (String) -> Unit,
) {
    private var pending: String? = null
    private var lastAt: Long? = null
    private var waiting: Job? = null

    fun typed(text: String) {
        pending = text
        if (waiting?.isActive == true) return
        val wait = lastAt?.let { it + intervalMs - now() } ?: 0L
        if (wait <= 0) return flush()
        waiting = scope.launch {
            delay(wait)
            waiting = null
            flush()
        }
    }

    /** Sends what still waits at once, before the field is submitted. */
    fun flush() {
        waiting?.cancel()
        waiting = null
        val text = pending ?: return
        pending = null
        lastAt = now()
        emit(text)
    }
}
