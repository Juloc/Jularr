package de.juloc.jularr.tv.subtitles

import de.juloc.jularr.core.api.AppApiException
import de.juloc.jularr.core.api.playbackextras.TvV1PlaybackTrack
import de.juloc.jularr.core.api.playbackextras.TvV1SubtitleOffer

/** What the server can do for subtitles. An older server has less, and the panel leaves those rows out. */
data class SubtitleServer(
    val canSearch: Boolean = false,
    val canRemember: Boolean = false,
    val keepsChoice: Boolean = false,
) {
    /** A 404 says the server does not have this one function; every other failure says nothing about that. */
    fun after(call: SubtitleCall, failure: Exception): SubtitleServer {
        if ((failure as? AppApiException)?.statusCode != 404) return this
        return when (call) {
            SubtitleCall.SEARCH -> copy(canSearch = false)
            SubtitleCall.TIMING -> copy(canRemember = false)
            SubtitleCall.CHOICE -> copy(keepsChoice = false)
        }
    }

    companion object {
        /** A server with the new calls says so by the timing it sends with each track. */
        fun of(tracks: List<TvV1PlaybackTrack>): SubtitleServer {
            val known = tracks.any { it.hasSubtitleTools }
            return SubtitleServer(canSearch = known, canRemember = known, keepsChoice = known)
        }
    }
}

enum class SubtitleCall { SEARCH, TIMING, CHOICE }

enum class SearchStatus { IDLE, RUNNING, DONE, FAILED, LIMITED, DOWNLOAD_FAILED }

/** "Search subtitles": the offers and what is happening with them. */
data class SubtitleSearch(
    val status: SearchStatus = SearchStatus.IDLE,
    val offers: List<TvV1SubtitleOffer> = emptyList(),
    /** The offer being fetched. */
    val downloading: String? = null,
)

/** Tracks the player can show: text, and pictures although older apps must skip those. */
val TvV1PlaybackTrack.isShowable: Boolean get() = isSubtitle && (isSupported || isPicture)
