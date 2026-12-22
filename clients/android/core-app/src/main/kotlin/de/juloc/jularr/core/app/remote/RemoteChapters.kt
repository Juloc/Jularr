package de.juloc.jularr.core.app.remote

import de.juloc.jularr.core.api.playbackextras.TvV1PlaybackChapter
import de.juloc.jularr.core.api.remote.RemoteStateV1

/** The TV's chapters in the player's shape: each one ends where the next begins. None without a running time. */
fun chaptersOf(state: RemoteStateV1): List<TvV1PlaybackChapter> {
    val duration = state.durationMs ?: return emptyList()
    val known = state.chapters.filter { it.startMs in 0 until duration }.sortedBy { it.startMs }.distinctBy { it.startMs }
    return known.mapIndexed { index, chapter ->
        TvV1PlaybackChapter(index, chapter.startMs, known.getOrNull(index + 1)?.startMs ?: duration, chapter.title)
    }
}
