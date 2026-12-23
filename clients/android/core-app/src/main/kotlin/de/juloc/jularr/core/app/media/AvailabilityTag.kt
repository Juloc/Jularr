package de.juloc.jularr.core.app.media

/** How much of a title is there, by the server's MediaAvailabilityState ids. */
data class CoverUnits(val stateId: Int, val available: Int, val monitored: Int)

/** Which tags a place shows: [COUNT_ONLY] where everything listed is there, so only a gap is worth a word. */
enum class TagPlace { BOTH, COUNT_ONLY, NONE }

sealed interface AvailabilityTag {
    data object None : AvailabilityTag
    data object Available : AvailabilityTag
    data class Count(val have: Int, val of: Int) : AvailabilityTag
}

/** Available, ProfileAudio, OtherAudio, PreferredSubtitles. */
private val THERE = setOf(1, 7, 8, 10)
/** Partial, PartialOtherAudio, PartialPreferredSubtitles. */
private val PARTLY = setOf(2, 9, 11)

/** Read as the website reads it: a partial title with only one monitored unit is simply there. */
fun availabilityTag(units: CoverUnits?, place: TagPlace): AvailabilityTag {
    if (units == null || place == TagPlace.NONE) return AvailabilityTag.None
    if (units.stateId in PARTLY && units.monitored > 1) {
        return AvailabilityTag.Count(units.available.coerceIn(0, units.monitored), units.monitored)
    }
    val there = units.stateId in THERE || units.stateId in PARTLY
    return if (there && place == TagPlace.BOTH) AvailabilityTag.Available else AvailabilityTag.None
}
