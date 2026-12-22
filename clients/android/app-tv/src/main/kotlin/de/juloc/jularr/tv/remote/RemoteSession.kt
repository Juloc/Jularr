package de.juloc.jularr.tv.remote

import de.juloc.jularr.core.api.playback.TvRemoteStateV1
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.launch

/** One stretch in the foreground. Switched off, the TV still waits for "Play on TV" and sends nothing about itself. */
internal suspend fun runRemote(isAllowed: Boolean, link: RemoteLink, reporter: RemoteReporter, states: StateFlow<TvRemoteStateV1>) =
    coroutineScope<Unit> {
        val reporting = if (isAllowed) launch { reporter.run(states) } else null
        link.run(isAllowed)
        reporting?.cancel()
    }
