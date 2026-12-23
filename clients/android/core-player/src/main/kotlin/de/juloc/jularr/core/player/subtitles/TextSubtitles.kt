package de.juloc.jularr.core.player.subtitles

import androidx.annotation.OptIn
import androidx.media3.common.util.UnstableApi
import androidx.media3.extractor.text.SubtitleParser
import androidx.media3.extractor.text.webvtt.WebvttParser

/** All lines of a WebVTT file. Takes a while for a long film: not on the main thread. */
@OptIn(UnstableApi::class)
fun parseWebVtt(bytes: ByteArray): CueTimeline<String> {
    val cues = ArrayList<TimedCue<String>>()
    WebvttParser().parse(bytes, SubtitleParser.OutputOptions.allCues()) { group ->
        val text = group.cues.mapNotNull { it.text?.toString()?.trim()?.takeIf(String::isNotEmpty) }.joinToString("\n")
        if (text.isNotEmpty()) cues.add(TimedCue(group.startTimeUs / 1000, group.endTimeUs / 1000, text))
    }
    return CueTimeline(cues)
}

/** A text track on the clock; [onLines] gets what is on screen, only when it changes. */
class TextSubtitleSource(
    val timeline: CueTimeline<String>,
    var timing: SubtitleTiming,
    private val onLines: (String) -> Unit,
) : SubtitleSource {
    private var shown: String? = null

    override fun show(videoMs: Long): Long? {
        val time = timing.trackTime(videoMs)
        val lines = timeline.activeAt(time).joinToString("\n") { it.value }
        if (lines != shown) {
            shown = lines
            onLines(lines)
        }
        return timeline.nextChangeAfter(time)?.let(timing::videoTime)
    }
}
