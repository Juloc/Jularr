package de.juloc.jularr.tv.subtitles

import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.media3.common.text.Cue
import de.juloc.jularr.core.player.subtitles.CueTimeline
import de.juloc.jularr.core.player.subtitles.PictureDecoder
import de.juloc.jularr.core.player.subtitles.PictureTrack
import de.juloc.jularr.core.player.subtitles.SubtitleSource
import de.juloc.jularr.core.player.subtitles.SubtitleTiming
import de.juloc.jularr.core.player.subtitles.TextSubtitleSource
import java.io.Closeable
import java.util.concurrent.Executors
import java.util.concurrent.atomic.AtomicInteger

/** One loaded track: it follows the clock and holds what the screen draws. */
internal sealed interface SubtitleLayer : SubtitleSource, Closeable {
    var timing: SubtitleTiming

    /** When the track has its lines, for "line starts now". */
    val timeline: CueTimeline<*>

    /** A newer part of the same track takes the place of [previous]: what is on screen stays until this one draws. */
    fun takeOver(previous: SubtitleLayer) = Unit
}

internal class TextLayer(cues: CueTimeline<String>, timing: SubtitleTiming) : SubtitleLayer {
    var lines by mutableStateOf("")
        private set
    private val source = TextSubtitleSource(cues, timing) { lines = it }

    override var timing by source::timing
    override val timeline get() = source.timeline
    override fun show(videoMs: Long) = source.show(videoMs)
    override fun close() = Unit
}

/** Pictures are decoded on a thread of their own, each only when it is due. */
internal class PictureLayer(private val track: PictureTrack, override var timing: SubtitleTiming) : SubtitleLayer {
    var cues by mutableStateOf(emptyList<Cue>())
        private set
    private val decoder = PictureDecoder(track)
    private val worker = Executors.newSingleThreadExecutor { Thread(it, "subtitle-pictures") }

    /** Counts the changes, so a slow decode never covers a newer one. */
    private val wanted = AtomicInteger()
    private var shown: Int? = null

    override val timeline get() = track.timeline

    override fun takeOver(previous: SubtitleLayer) {
        cues = (previous as? PictureLayer)?.cues ?: return
        // No picture of this track: the first look replaces or removes what was taken over.
        shown = NONE_SHOWN
    }

    override fun show(videoMs: Long): Long? {
        val time = timing.trackTime(videoMs)
        val sample = track.timeline.activeAt(time).lastOrNull()?.value
        if (sample != shown) {
            shown = sample
            val number = wanted.incrementAndGet()
            if (sample == null) {
                cues = emptyList()
            } else if (!worker.isShutdown) {
                worker.execute {
                    if (number != wanted.get()) return@execute
                    // A broken packet shows nothing; the next one is tried as usual.
                    val decoded = runCatching { decoder.decode(sample) }.getOrDefault(emptyList())
                    if (number == wanted.get()) cues = decoded
                }
            }
        }
        return track.timeline.nextChangeAfter(time)?.let(timing::videoTime)
    }

    private companion object {
        const val NONE_SHOWN = -1
    }

    override fun close() {
        wanted.incrementAndGet()
        worker.execute { track.close() }
        worker.shutdown()
    }
}
