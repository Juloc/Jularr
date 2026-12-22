package de.juloc.jularr.tv.subtitles

import de.juloc.jularr.core.api.AppApiException
import de.juloc.jularr.core.api.playbackextras.TvV1SubtitleFont
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Deferred
import kotlinx.coroutines.async
import kotlinx.coroutines.delay
import kotlinx.coroutines.withTimeoutOrNull

private const val FONTS_LIMIT_BYTES = 40L * 1024 * 1024
private const val FONT_TRIES = 3
private const val FONT_PAUSE_MS = 15_000L
/** A cached answer takes milliseconds, so the first layer usually has the file's fonts. */
private const val FONT_GRACE_MS = 700L

/** Name and content of each font. */
internal typealias SubtitleFontFiles = List<Pair<String, ByteArray>>

/** A layer made with the fonts that were there; while they are still coming, [later] makes it anew with them. */
internal class Fonted<T>(val layer: T, val later: (suspend () -> T?)?)

/**
 * The fonts attached to the video file, fetched on their own so that no subtitle waits for them or fails with them.
 * One fetch at a time; [scope] ends it with the player. Without them the system's fonts stay. Main thread only.
 */
internal class SubtitleFonts(
    private val list: suspend () -> List<TvV1SubtitleFont>,
    private val read: suspend (index: Int) -> ByteArray,
    private val scope: CoroutineScope,
    private val onUnauthorized: () -> Unit,
    private val pause: suspend (Long) -> Unit = { delay(it) },
    private val graceMs: Long = FONT_GRACE_MS,
) {
    /** Set once the server has answered for good. */
    private var loaded: SubtitleFontFiles? = null
    private var job: Deferred<SubtitleFontFiles>? = null

    /** Starts fetching, unless the fonts are here or on their way. */
    fun start() {
        if (loaded == null && job?.isActive != true) job = scope.async { fetch() }
    }

    /**
     * What [build] makes with the fonts that are there within the grace, without any when they take longer or cannot
     * be used. [Fonted.later] gives null when none come after all.
     */
    suspend fun <T> fonted(build: suspend (SubtitleFontFiles) -> T): Fonted<T> {
        val files = inTime()
        if (files == null) {
            val running = job
            return Fonted(build(emptyList())) { running?.await()?.takeIf { it.isNotEmpty() }?.let { build(it) } }
        }
        val layer = try {
            build(files)
        } catch (cancel: CancellationException) {
            throw cancel
        } catch (failure: Throwable) {
            if (files.isEmpty()) throw failure
            build(emptyList())
        }
        return Fonted(layer, null)
    }

    /** The fonts, empty when there are none to be had; null while they take longer than the grace. */
    suspend fun inTime(): SubtitleFontFiles? {
        start()
        return loaded ?: job?.let { running -> withTimeoutOrNull(graceMs) { running.await() } }
    }

    private suspend fun fetch(): SubtitleFontFiles = try {
        var total = 0L
        tried { list() }.mapNotNull { font ->
            total += font.sizeBytes
            if (total > FONTS_LIMIT_BYTES) null else font.name to tried { read(font.index) }
        }.also { loaded = it }
    } catch (cancel: CancellationException) {
        throw cancel
    } catch (failure: Throwable) {
        // After a passing failure the next track that wants them asks again.
        if ((failure as? AppApiException)?.statusCode == 401) onUnauthorized() else if (!isPassing(failure)) loaded = emptyList()
        emptyList()
    }

    private suspend fun <T> tried(call: suspend () -> T): T {
        repeat(FONT_TRIES - 1) {
            try {
                return call()
            } catch (cancel: CancellationException) {
                throw cancel
            } catch (failure: Exception) {
                if (!isPassing(failure)) throw failure
                pause(FONT_PAUSE_MS)
            }
        }
        return call()
    }
}
