package de.juloc.jularr.core.app.remote

import de.juloc.jularr.core.api.remote.RemoteTvV1

/** How a TV stands in the list: ready to choose, or why not. */
enum class TvAvailability { Ready, NotOpen, TurnedOff }

/** Switched off in its own settings wins: opening the app there would not help. */
fun availabilityOf(tv: RemoteTvV1): TvAvailability = when {
    !tv.isAllowed -> TvAvailability.TurnedOff
    !tv.isOpen -> TvAvailability.NotOpen
    else -> TvAvailability.Ready
}

/** The TV the bar shows: the last steered one while its player is on, else the first whose player is on. */
fun barTv(tvs: List<RemoteTvV1>, lastSteeredId: String?): RemoteTvV1? {
    val playing = tvs.filter { it.hasPlayer && it.isAllowed }
    return playing.firstOrNull { it.id == lastSteeredId } ?: playing.firstOrNull()
}
