package de.juloc.jularr.core.app.search

import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch

const val SEARCH_DELAY_MS = 300L

/** Waits until typing pauses; a newer text drops the older one before it is asked. */
class Debounce(
    private val scope: CoroutineScope,
    private val delayMs: Long = SEARCH_DELAY_MS,
    private val run: (String) -> Unit,
) {
    private var job: Job? = null
    private var last = ""

    /** An empty text answers at once. */
    fun typed(value: String) {
        val text = value.trim()
        if (text == last) return
        last = text
        job?.cancel()
        if (text.isEmpty()) return run(text)
        job = scope.launch {
            delay(delayMs)
            run(text)
        }
    }

    /** The viewer asked for it: no waiting. */
    fun now(value: String) {
        job?.cancel()
        last = value.trim()
        run(last)
    }
}
