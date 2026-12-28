package de.juloc.jularr.core.player.subtitles

import java.io.Closeable
import java.io.File
import java.io.RandomAccessFile

/**
 * The still encoded pictures of one track. They lie in a file and only their places are in memory, so a film with
 * thousands of pictures costs a few hundred kilobytes. Both the file and the count are bounded.
 */
class PictureSampleStore(
    private val file: File,
    private val maxBytes: Long = MAX_BYTES,
    private val maxSamples: Int = MAX_SAMPLES,
) : Closeable {
    private val data = RandomAccessFile(file, "rw").apply { setLength(0) }
    private val places = ArrayList<Long>()
    private val lengths = ArrayList<Int>()
    private var closed = false

    val size: Int get() = places.size

    /** The sample's number, or null when it does not fit any more. */
    @Synchronized
    fun add(bytes: ByteArray, length: Int = bytes.size): Int? {
        if (closed || length > MAX_SAMPLE_BYTES || places.size >= maxSamples) return null
        val end = data.length()
        if (end + length > maxBytes) return null
        data.seek(end)
        data.write(bytes, 0, length)
        places.add(end)
        lengths.add(length)
        return places.lastIndex
    }

    @Synchronized
    fun read(sample: Int): ByteArray? {
        if (closed || sample !in places.indices) return null
        val bytes = ByteArray(lengths[sample])
        data.seek(places[sample])
        data.readFully(bytes)
        return bytes
    }

    @Synchronized
    override fun close() {
        if (closed) return
        closed = true
        data.close()
        file.delete()
    }

    companion object {
        const val MAX_BYTES = 128L * 1024 * 1024
        const val MAX_SAMPLES = 50_000
        const val MAX_SAMPLE_BYTES = 4 * 1024 * 1024
    }
}
