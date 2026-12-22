package de.juloc.jularr.core.player

/** A quarter of the app's memory class for buffered media, at least 24 MB and at most 64 MB. */
internal fun bufferTargetBytes(memoryClassMb: Int): Int = (memoryClassMb / 4).coerceIn(24, 64) * 1024 * 1024

internal const val CONNECTION_RETRIES = 8

/**
 * The pause before retry [errorCount] (from 1) of a lost connection or a busy server; null gives up. The pauses grow to
 * ten seconds and add up to about a minute, long enough for a short network drop or a server restart.
 */
internal fun connectionRetryDelayMs(errorCount: Int): Long? =
    if (errorCount in 1..CONNECTION_RETRIES) minOf(1_000L shl (errorCount - 1), 10_000L) else null
