package de.juloc.jularr.core.player.subtitles

import androidx.annotation.OptIn
import androidx.media3.common.C
import androidx.media3.common.DataReader
import androidx.media3.common.Format
import androidx.media3.common.MimeTypes
import androidx.media3.common.util.ParsableByteArray
import androidx.media3.common.util.UnstableApi
import androidx.media3.extractor.DefaultExtractorInput
import androidx.media3.extractor.Extractor
import androidx.media3.extractor.ExtractorOutput
import androidx.media3.extractor.PositionHolder
import androidx.media3.extractor.SeekMap
import androidx.media3.extractor.TrackOutput
import androidx.media3.extractor.mkv.MatroskaExtractor
import androidx.media3.extractor.text.SubtitleParser
import java.io.Closeable
import java.io.File
import java.io.InputStream

/** A picture track as read: what is due when, and the packets to decode then. */
class PictureTrack internal constructor(
    internal val mimeType: String,
    internal val initialization: List<ByteArray>,
    val timeline: CueTimeline<Int>,
    private val store: PictureSampleStore,
) : Closeable {
    internal fun sample(index: Int): ByteArray? = store.read(index)
    override fun close() = store.close()
}

private const val PGS_LONGEST_MS = 60_000L
private const val VOBSUB_LONGEST_MS = 10_000L

/**
 * Reads a Matroska stream that holds one PGS or VobSub track, keeping the pictures encoded in [file]. Blocks: not on the
 * main thread. A track that outgrows the store's bounds ends early. [isActive] lets the caller give up.
 */
@OptIn(UnstableApi::class)
fun readMatroskaPictures(stream: InputStream, file: File, isActive: () -> Boolean = { true }): PictureTrack {
    val store = PictureSampleStore(file)
    try {
        val output = PictureOutput(store)
        val extractor = MatroskaExtractor(
            SubtitleParser.Factory.UNSUPPORTED,
            MatroskaExtractor.FLAG_EMIT_RAW_SUBTITLE_DATA or MatroskaExtractor.FLAG_DISABLE_SEEK_FOR_CUES,
        )
        extractor.init(output)
        val input = DefaultExtractorInput(
            DataReader { buffer, offset, length -> stream.read(buffer, offset, length) },
            0L,
            C.LENGTH_UNSET.toLong(),
        )
        val seek = PositionHolder()
        var result = Extractor.RESULT_CONTINUE
        while (result == Extractor.RESULT_CONTINUE && !output.full) {
            check(isActive()) { "Reading the picture subtitles was given up." }
            result = extractor.read(input, seek)
            // The stream only goes forward.
            if (result == Extractor.RESULT_SEEK) {
                check(seek.position >= input.position) { "Unexpected Matroska layout." }
                input.skipFully((seek.position - input.position).toInt())
                result = Extractor.RESULT_CONTINUE
            }
        }
        extractor.release()
        val format = checkNotNull(output.format) { "No subtitle track in the stream." }
        val mimeType = checkNotNull(format.sampleMimeType)
        check(mimeType == MimeTypes.APPLICATION_PGS || mimeType == MimeTypes.APPLICATION_VOBSUB) { "Not a picture subtitle: $mimeType" }
        val longest = if (mimeType == MimeTypes.APPLICATION_PGS) PGS_LONGEST_MS else VOBSUB_LONGEST_MS
        return PictureTrack(mimeType, format.initializationData, pictureTimeline(output.samples, longest), store)
    } catch (failure: Throwable) {
        store.close()
        throw failure
    }
}

@OptIn(UnstableApi::class)
private class PictureOutput(private val store: PictureSampleStore) : ExtractorOutput, TrackOutput {
    val samples = ArrayList<PictureSample>()
    var format: Format? = null
    var full = false
    private var pending = ByteArray(64 * 1024)
    private var filled = 0

    override fun track(id: Int, type: Int): TrackOutput = this
    override fun endTracks() = Unit
    override fun seekMap(seekMap: SeekMap) = Unit

    override fun format(format: Format) {
        this.format = format
    }

    override fun sampleData(input: DataReader, length: Int, allowEndOfInput: Boolean, sampleDataPart: Int): Int {
        room(length)
        val read = input.read(pending, filled, length)
        if (read > 0) filled += read
        return read
    }

    override fun sampleData(data: ParsableByteArray, length: Int, sampleDataPart: Int) {
        room(length)
        data.readBytes(pending, filled, length)
        filled += length
    }

    override fun sampleMetadata(timeUs: Long, flags: Int, size: Int, offset: Int, cryptoData: TrackOutput.CryptoData?) {
        val start = filled - offset - size
        if (start >= 0 && size > 0) {
            val bytes = pending.copyOfRange(start, start + size)
            val pgs = format?.sampleMimeType == MimeTypes.APPLICATION_PGS
            val index = store.add(bytes)
            if (index == null) {
                full = true
            } else {
                samples.add(
                    PictureSample(
                        index,
                        timeUs / 1000,
                        isClear = pgs && PictureSignals.isPgsClear(bytes),
                        stopAfterMs = if (pgs) null else PictureSignals.vobsubStopMs(bytes),
                    ),
                )
            }
        }
        // What belongs to the next sample moves to the front.
        System.arraycopy(pending, filled - offset, pending, 0, offset)
        filled = offset
    }

    private fun room(length: Int) {
        val needed = filled + length
        check(needed <= PictureSampleStore.MAX_SAMPLE_BYTES * 2) { "Subtitle packet too large." }
        if (needed > pending.size) pending = pending.copyOf(maxOf(needed, pending.size * 2))
    }
}
