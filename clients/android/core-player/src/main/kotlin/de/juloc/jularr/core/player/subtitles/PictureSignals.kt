package de.juloc.jularr.core.player.subtitles

/** What can be read from a picture subtitle's packet without decoding its picture. */
internal object PictureSignals {
    private const val PGS_COMPOSITION = 0x16

    /** A PGS display set without any object only takes the picture before it away. */
    fun isPgsClear(data: ByteArray): Boolean {
        var at = 0
        while (at + 3 <= data.size) {
            val type = data.byte(at)
            val length = data.word(at + 1)
            // Width, height, frame rate, number, state, palette flag and id, then the count of objects.
            if (type == PGS_COMPOSITION) return length >= 11 && at + 14 <= data.size && data.byte(at + 13) == 0
            at += 3 + length
        }
        return false
    }

    /** After how many milliseconds a VobSub picture says it goes away; null when it does not say. */
    fun vobsubStopMs(data: ByteArray): Long? {
        if (data.size < 4) return null
        var sequence = data.word(2)
        while (sequence >= 4 && sequence + 4 <= data.size) {
            val date = data.word(sequence)
            val next = data.word(sequence + 2)
            var at = sequence + 4
            commands@ while (at < data.size) {
                when (data.byte(at)) {
                    // Delays are counted in 1024 steps of the 90 kHz clock.
                    0x02 -> return date * 1024L / 90
                    0x00, 0x01 -> at += 1
                    0x03, 0x04 -> at += 3
                    0x05 -> at += 7
                    0x06 -> at += 5
                    0x07 -> at += 1 + if (at + 3 <= data.size) data.word(at + 1) else data.size
                    else -> break@commands
                }
            }
            if (next <= sequence) return null
            sequence = next
        }
        return null
    }

    private fun ByteArray.byte(at: Int): Int = this[at].toInt() and 0xFF
    private fun ByteArray.word(at: Int): Int = (byte(at) shl 8) or byte(at + 1)
}
