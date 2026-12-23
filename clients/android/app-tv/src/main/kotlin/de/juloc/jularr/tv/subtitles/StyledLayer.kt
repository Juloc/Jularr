package de.juloc.jularr.tv.subtitles

import android.app.ActivityManager
import android.content.Context
import android.graphics.Bitmap
import android.os.Handler
import android.os.Looper
import android.os.SystemClock
import android.system.Os
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.ui.unit.IntSize
import de.juloc.jularr.core.player.subtitles.CueTimeline
import de.juloc.jularr.core.player.subtitles.SubtitleTiming
import de.juloc.jularr.core.player.subtitles.TimedCue
import io.github.peerless2012.ass.Ass
import io.github.peerless2012.ass.AssRender
import io.github.peerless2012.ass.AssTexType
import io.github.peerless2012.ass.AssTrack
import kotlinx.coroutines.asCoroutineDispatcher
import kotlinx.coroutines.withContext
import java.util.concurrent.Executors
import java.util.concurrent.atomic.AtomicLong

/** One coverage mask of libass with its place in the frame and its colour. */
internal class StyledImage(val bitmap: Bitmap, val x: Int, val y: Int, val argb: Int)

internal class StyledFrame(val size: IntSize, val images: List<StyledImage>)

private const val FRAME_MS = 42L
private const val NOTHING = Long.MIN_VALUE

/** libass gives RRGGBBTT, where TT is transparency. */
internal fun assColorToArgb(color: Int): Int = ((0xFF - (color and 0xFF)) shl 24) or (color ushr 8)

/** The frame libass draws into: the picture area, not larger than the device can afford. */
internal fun styledFrameSize(area: IntSize, lowMemory: Boolean): IntSize {
    if (area.width <= 0 || area.height <= 0) return IntSize.Zero
    val (maxWidth, maxHeight) = if (lowMemory) 1280 to 720 else 1920 to 1080
    val scale = minOf(1f, maxWidth.toFloat() / area.width, maxHeight.toFloat() / area.height)
    return IntSize((area.width * scale).toInt(), (area.height * scale).toInt())
}

/**
 * A styled track drawn by libass, so signs and songs look as the file says. Everything native runs on one thread, at
 * most 24 times a second, and only while something is on screen.
 */
internal class StyledLayer private constructor(
    private val native: Native,
    override val timeline: CueTimeline<Unit>,
    override var timing: SubtitleTiming,
    private val lowMemory: Boolean,
    private val onResized: () -> Unit,
    private val onFailure: () -> Unit,
) : SubtitleLayer {
    var frame by mutableStateOf<StyledFrame?>(null)
        private set

    /** Set while the file's fonts are still coming: makes this layer anew with them. */
    var later: (suspend () -> StyledLayer?)? = null
    private val main = Handler(Looper.getMainLooper())
    private val wanted = AtomicLong(NOTHING)
    private var latest: StyledFrame? = null
    private var visible = false
    private var closed = false
    private var size = IntSize.Zero

    // Only the worker touches these.
    private var renderedAt = 0L

    override fun takeOver(previous: SubtitleLayer) {
        // Until this one has drawn, the frame of the one before stays.
        latest = (previous as? StyledLayer)?.frame
    }

    fun resize(area: IntSize, video: IntSize) {
        val next = styledFrameSize(area, lowMemory)
        if (closed || next == IntSize.Zero || next == size) return
        size = next
        native.run {
            if (video.width > 0 && video.height > 0) render?.setStorageSize(video.width, video.height)
            render?.setFrameSize(next.width, next.height)
        }
        onResized()
    }

    override fun show(videoMs: Long): Long? {
        val time = timing.trackTime(videoMs)
        visible = timeline.activeAt(time).isNotEmpty()
        if (!visible) {
            frame = null
            return timeline.nextStartAfter(time)?.let(timing::videoTime)
        }
        frame = latest
        request(time)
        val change = timeline.nextChangeAfter(time)?.let(timing::videoTime)
        return if (change == null) videoMs + FRAME_MS else minOf(change, videoMs + FRAME_MS)
    }

    private fun request(time: Long) {
        if (closed || size == IntSize.Zero) return
        // A render already waiting takes the newest time.
        if (wanted.getAndSet(time) != NOTHING) return
        val drawn = size
        native.run {
            val wait = renderedAt + FRAME_MS - 1 - SystemClock.elapsedRealtime()
            if (wait > 0) Thread.sleep(wait)
            val at = wanted.getAndSet(NOTHING)
            renderedAt = SystemClock.elapsedRealtime()
            try {
                val rendered = render?.renderFrame(at, AssTexType.BITMAP_ALPHA)
                if (rendered != null && rendered.changed == 0) return@run
                val images = rendered?.images.orEmpty().mapNotNull { image ->
                    image.bitmap?.let { StyledImage(it, image.x, image.y, assColorToArgb(image.color)) }
                }
                publish(StyledFrame(drawn, images))
            } catch (failure: Throwable) {
                main.post { if (!closed) onFailure() }
            }
        }
    }

    private fun publish(next: StyledFrame) {
        main.post {
            if (closed) return@post
            latest = next
            if (visible) frame = next
        }
    }

    override fun close() {
        if (closed) return
        closed = true
        frame = null
        native.close()
    }

    private class Native(cacheFolder: String) {
        val worker = Executors.newSingleThreadExecutor { Thread(it, "subtitle-style") }
        private var ass: Ass? = null
        private var track: AssTrack? = null
        var render: AssRender? = null
            private set
        private val folder = cacheFolder

        fun load(text: ByteArray, fonts: List<Pair<String, ByteArray>>, cacheMb: Int, isPart: Boolean): CueTimeline<Unit> {
            // Where fontconfig keeps its index of the system fonts, the fallback for names the file does not bring.
            Os.setenv("XDG_CACHE_HOME", folder, true)
            val library = Ass().also { ass = it }
            fonts.forEach { (name, bytes) -> library.addFont(name, bytes) }
            val script = library.createTrack().also { track = it }
            script.readBuffer(text)
            val events = script.getEvents()
            // A part of a track may well have no lines; a whole track without any is no styled subtitle.
            check(isPart || events != null) { "The styled subtitle has no lines." }
            val renderer = library.createRender().also { render = it }
            renderer.setTrack(script)
            renderer.setCacheLimit(GLYPHS, cacheMb)
            return CueTimeline(events?.map { TimedCue(it.start, it.start + it.duration, Unit) }.orEmpty())
        }

        fun run(action: Native.() -> Unit) {
            if (!worker.isShutdown) worker.execute { action() }
        }

        fun close() {
            run {
                render?.release()
                track?.release()
                ass?.release()
            }
            worker.shutdown()
        }
    }

    companion object {
        private const val GLYPHS = 2_000
        private const val SMALL_HEAP_MB = 192

        /** Loads the native library; throws when it or the text cannot be used, and the caller shows plain text. */
        suspend fun load(
            context: Context,
            text: ByteArray,
            fonts: List<Pair<String, ByteArray>>,
            timing: SubtitleTiming,
            isPart: Boolean,
            onResized: () -> Unit,
            onFailure: () -> Unit,
        ): StyledLayer {
            val memory = context.getSystemService(ActivityManager::class.java)
            val lowMemory = memory.isLowRamDevice || memory.memoryClass <= SMALL_HEAP_MB
            val native = Native(context.cacheDir.absolutePath)
            var loaded = false
            try {
                val timeline = withContext(native.worker.asCoroutineDispatcher()) {
                    native.load(text, fonts, if (lowMemory) 16 else 48, isPart)
                }
                loaded = true
                return StyledLayer(native, timeline, timing, lowMemory, onResized, onFailure)
            } finally {
                if (!loaded) native.close()
            }
        }
    }
}
