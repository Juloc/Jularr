package de.juloc.jularr.core.app

import kotlinx.coroutines.delay
import kotlinx.coroutines.withTimeout

/** Waits for the result instead of a fixed time, which a busy machine misses. */
internal suspend fun until(done: () -> Boolean) = withTimeout(5_000) { while (!done()) delay(5) }
