package de.juloc.jularr.tv.remote

/** The pause after a failed call: 1 s, then double, at most 30 s. */
internal class RemoteBackoff {
    private var pause = FIRST_MS

    fun next(): Long = pause.also { pause = (pause * 2).coerceAtMost(MAXIMUM_MS) }

    fun reset() {
        pause = FIRST_MS
    }

    private companion object {
        const val FIRST_MS = 1_000L
        const val MAXIMUM_MS = 30_000L
    }
}
