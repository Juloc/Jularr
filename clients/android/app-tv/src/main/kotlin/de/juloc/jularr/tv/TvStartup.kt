package de.juloc.jularr.tv

import android.content.Context
import android.os.Handler
import android.os.Looper
import android.view.View
import android.view.ViewTreeObserver
import coil3.SingletonImageLoader
import coil3.network.NetworkHeaders
import coil3.network.httpHeaders
import coil3.request.ImageRequest
import coil3.size.Size
import de.juloc.jularr.core.model.InstanceCapabilities
import de.juloc.jularr.tv.home.HomeData
import de.juloc.jularr.tv.home.HomeFirstScreen
import de.juloc.jularr.tv.home.HomeSnapshotPreload
import de.juloc.jularr.tv.home.HomeSnapshotStore
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Deferred
import kotlinx.coroutines.async
import kotlinx.coroutines.coroutineScope
import java.util.concurrent.atomic.AtomicBoolean
import java.util.concurrent.atomic.AtomicReference

/** What the start read from disk: the server, the rights last given and the last known Home. */
internal class TvStartRead(
    val origin: String,
    val capabilities: InstanceCapabilities?,
    val homeSnapshot: HomeSnapshotPreload?,
)

/**
 * Reads what the first picture needs in parallel with the window opening, off the main thread, and asks for the
 * pictures of the first screen at once. The first start of the entry host takes the result; nothing is read twice.
 */
internal class TvStartup(
    scope: CoroutineScope,
    io: CoroutineDispatcher,
    private val context: Context,
    settings: TvServerSettings,
    private val session: TvV1DeviceSession,
    capabilityStore: TvCapabilitiesStore,
    snapshots: HomeSnapshotStore,
    clock: () -> Long = System::currentTimeMillis,
) {
    private val unused = AtomicBoolean(true)
    private val pendingSnapshot = AtomicReference<HomeSnapshotPreload?>()
    private val read: Deferred<TvStartRead?> = scope.async(io) {
        val origin = settings.origin ?: return@async null
        session.selectServer(origin)
        if (!session.hasDeviceToken) return@async TvStartRead(origin, null, null)
        val key = tvAccountKey(origin, session.accountKey)
        coroutineScope {
            val capabilities = async { capabilityStore.read(key) }
            val snapshot = async { snapshots.read(key) }
            val known = capabilities.await()
            val home = snapshot.await()
            if (known != null && home != null) prefetch(origin, home, clock())
            TvStartRead(origin, known, known?.let { HomeSnapshotPreload(key, home) })
        }
    }

    /** The result of the first read, once; null when somebody took it before or the server was never set up. */
    suspend fun first(): TvStartRead? = read.await()?.takeIf { unused.getAndSet(false) }?.also { pendingSnapshot.set(it.homeSnapshot) }

    /** The Home snapshot of the first read, once, for the first Home. */
    fun consumeHomeSnapshot(): HomeSnapshotPreload? = pendingSnapshot.getAndSet(null)

    /** The viewer sets up another server: what was read belongs to the old one. */
    fun discard() {
        unused.set(false)
        pendingSnapshot.set(null)
    }

    /** Pictures come from the disk cache when they are there, and from the server once otherwise. */
    private fun prefetch(origin: String, home: HomeData, now: Long) {
        val headers = session.authenticatedTokenStore().current?.let { NetworkHeaders.Builder().set("Authorization", "Bearer $it").build() }
        val density = context.resources.displayMetrics.density
        val loader = SingletonImageLoader.get(context)
        HomeFirstScreen.images(home, now).forEach { image ->
            val source = resolveArtworkSource(origin, image.url) ?: return@forEach
            val request = ImageRequest.Builder(context).data(source.url)
                .size(Size((image.width.value * density).toInt(), (image.height.value * density).toInt()))
                .also { if (source.authenticated && headers != null) it.httpHeaders(headers) }
                .build()
            loader.enqueue(request)
        }
    }
}

/**
 * Holds the first draw back until the first state of the app is known, so the system's start window stays until
 * there is something real to show. At most [HOLD_MILLIS] later it draws anyway.
 */
internal class TvFirstDraw(private val content: View) {
    private var open = false
    private val gate = ViewTreeObserver.OnPreDrawListener { open }

    init {
        content.viewTreeObserver.addOnPreDrawListener(gate)
        Handler(Looper.getMainLooper()).postDelayed(::release, HOLD_MILLIS)
    }

    fun release() {
        if (open) return
        open = true
        if (content.viewTreeObserver.isAlive) content.viewTreeObserver.removeOnPreDrawListener(gate)
        content.invalidate()
    }

    private companion object {
        const val HOLD_MILLIS = 400L
    }
}
