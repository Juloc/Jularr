package de.juloc.jularr.tv.subtitles

import android.content.Context
import android.os.SystemClock
import androidx.annotation.OptIn
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.ui.unit.IntSize
import androidx.media3.common.util.UnstableApi
import de.juloc.jularr.core.api.AppApiException
import de.juloc.jularr.core.api.playbackextras.TvV1PlaybackExtrasClient
import de.juloc.jularr.core.api.playbackextras.TvV1PlaybackTrack
import de.juloc.jularr.core.api.playbackextras.TvV1SubtitleClient
import de.juloc.jularr.core.player.JularrMedia3Player
import de.juloc.jularr.core.player.subtitles.SubtitleClock
import de.juloc.jularr.core.player.subtitles.SubtitleTiming
import de.juloc.jularr.tv.R
import de.juloc.jularr.tv.player.RowAction
import de.juloc.jularr.tv.player.SubtitlePanelData
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.delay
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock

/** A held key changes the timing many times; the server hears of it once it rests. */
private const val TIMING_REST_MS = 900L
private const val FAILED_SHOWN_MS = 4_000L
private const val NO_LINE_SHOWN_MS = 2_000L

/**
 * The subtitles of one video: which tracks show, their timing, their look and the search. The film is never reopened
 * for any of it. Main thread only.
 */
@OptIn(UnstableApi::class)
internal class TvSubtitles(
    context: Context,
    private val player: JularrMedia3Player,
    private val mediaAssetId: Long,
    private val extras: TvV1PlaybackExtrasClient,
    private val server: TvV1SubtitleClient,
    private val onUnauthorized: () -> Unit,
) {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)

    /** Saves outlive the player, so that leaving never loses the last change. */
    private val saves = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    private val clock = SubtitleClock(player.player)
    private val prefs = SubtitlePrefs(context)
    private val loader = SubtitleLoader(
        context, mediaAssetId, server, scope, onUnauthorized,
        onStyledResized = { clock.refresh() },
        onStyledFailure = { key -> showPlain(key) },
    )
    private val slots = listOf(Slot(), Slot())

    /** Tracks libass failed on; they show as plain text. */
    private val plain = mutableSetOf<String>()

    var tracks by mutableStateOf(emptyList<TvV1PlaybackTrack>())
        private set
    var appearance by mutableStateOf(prefs.load())
        private set
    var features by mutableStateOf(SubtitleServer())
        private set
    var search by mutableStateOf(SubtitleSearch())
        private set

    /** Counts up when a downloaded track is shown and the panel may close. */
    var downloaded by mutableIntStateOf(0)
        private set
    private val synced = SyncedTracks()
    private var timingJob: Job? = null
    private var timingSave: (suspend () -> Unit)? = null
    private var choiceJob: Job? = null
    private var searchJob: Job? = null

    private class Slot {
        var key by mutableStateOf<String?>(null)
        var layer by mutableStateOf<SubtitleLayer?>(null)
        var job: Job? = null
        /** The chosen track takes long to come. */
        var isLoading by mutableStateOf(false)
    }

    /** One call at a time for each track, also when it is chosen again while the old call still waits. */
    private val calls = mutableMapOf<String, Mutex>()
    private var hasFailed by mutableStateOf(false)
    private var failedJob: Job? = null
    private var isNoLineNear by mutableStateOf(false)
    private var noLineJob: Job? = null

    /** The line at the subtitle's place while the first track is loading, or after one could not be loaded. */
    val notice: Int?
        get() = when {
            hasFailed -> R.string.tv_player_subtitle_failed
            slots[0].isLoading -> R.string.tv_player_subtitle_loading
            else -> null
        }
    val isFirstLoading: Boolean get() = slots[0].isLoading

    val first: SubtitleLayer? get() = slots[0].layer
    val second: SubtitleLayer? get() = slots[1].layer

    /** Of two chosen tracks, the place (0 first, 1 second) of the one the synchronise panel does not move; null with one. */
    val unmoved: Int? get() = if (slots.all { it.key != null }) 1 - synced.slot else null

    init {
        SubtitleLoader.sweep(context)
    }

    /** The video's tracks and what the server chose for this account. */
    fun start(all: List<TvV1PlaybackTrack>) {
        take(all)
        val chosen = tracks.firstOrNull { it.isSelected && !it.isSecond } ?: return
        show(0, chosen.key)
        tracks.firstOrNull { it.isSecond && it.key != chosen.key && !it.isPicture }?.let { show(1, it.key) }
    }

    private fun take(all: List<TvV1PlaybackTrack>) {
        tracks = all.filter { it.isShowable }
        features = SubtitleServer.of(all)
        tracks.forEach { synced.keep(it.key, SubtitleTiming(it.offsetMs, it.tempo)) }
    }

    fun panelData() = SubtitlePanelData(
        tracks = tracks,
        first = slots[0].key,
        second = slots[1].key,
        sync = synced.state,
        isSyncSecond = synced.slot == 1,
        firstTiming = synced.timingOf(slots[0].key),
        appearance = appearance,
        server = features,
        search = search,
        isNoLineNear = isNoLineNear,
        loading = slots.filter { it.isLoading }.mapNotNull { it.key }.toSet(),
    )

    /** True when the action was one of the subtitles'. */
    fun activate(action: RowAction, positionMs: Long): Boolean {
        when (action) {
            is RowAction.Subtitle -> chooseFirst(action.key)
            is RowAction.SecondSubtitle -> chooseSecond(action.key)
            is RowAction.SubtitleSyncTrack -> moveTrack(action.slot)
            RowAction.LineStartsNow -> slots[synced.slot].layer?.let { layer ->
                synced.state.lineStartsNow(layer.timeline, positionMs)?.let { retime(it) } ?: showNoLine()
            }
            is RowAction.SubtitleTempo -> retime(synced.state.tempo(action.tempo))
            RowAction.SubtitleMarkPoint -> synced.apply(synced.state.mark(positionMs))
            RowAction.SubtitleApplyPoints -> retime(synced.state.match(positionMs))
            RowAction.SubtitleRestartPoints -> synced.apply(synced.state.restartPoints())
            RowAction.SubtitleReset -> retime(synced.state.reset())
            RowAction.SubtitleRemember -> retime(synced.state.copy(remember = !synced.state.remember), save = true)
            RowAction.KeepOriginalStyle -> {
                change(appearance.copy(keepOriginalStyle = !appearance.keepOriginalStyle))
                val track = tracks.firstOrNull { it.key == slots[0].key }
                if (track?.isStyled == true) show(0, track.key)
            }
            RowAction.ResetAppearance -> {
                val kept = appearance.keepOriginalStyle
                change(appearance.reset())
                if (!kept) slots[0].key?.let { show(0, it) }
            }
            is RowAction.SearchLanguage -> search(action.language)
            is RowAction.Offer -> download(action.id)
            else -> return false
        }
        return true
    }

    fun adjust(action: RowAction, direction: Int, repeat: Int): Boolean {
        when (action) {
            RowAction.SubtitleShift -> retime(synced.state.shiftBy(direction, repeat))
            RowAction.SubtitleCustomTempo -> retime(synced.state.tempoBy(direction))
            is RowAction.Appearance -> change(appearance.step(action.field, direction))
            else -> return false
        }
        return true
    }

    /** The synchronise panel opens on the first track again, unless the two-point helper waits for its second point. */
    fun syncPanelClosed() {
        if (synced.state.firstPoint == null) moveTrack(0)
    }

    private fun moveTrack(index: Int) {
        // A change that still rests belongs to the track before.
        flushTiming()
        synced.choose(index)
    }

    /** The picture area in pixels and the video's own size, which styled tracks are drawn for. */
    fun resize(area: IntSize, video: IntSize) {
        (first as? StyledLayer)?.resize(area, video)
    }

    fun close() {
        scope.cancel()
        clock.release()
        slots.forEach { it.layer?.close() }
        flushTiming()
    }

    private fun change(next: SubtitleAppearance) {
        appearance = next
        prefs.save(next)
    }

    private fun chooseFirst(key: String?) {
        if (key == null || key == slots[1].key) show(1, null)
        show(0, key, isChosen = true)
    }

    private fun chooseSecond(key: String?) {
        if (key != null && key == slots[0].key) return
        show(1, key, isChosen = true)
    }

    /**
     * Puts [key] into a slot. The newest choice counts, however slowly the one before arrives. A choice made by hand
     * ([isChosen]) is saved at once, since a track may take long and the player may be left before.
     */
    private fun show(index: Int, key: String?, isChosen: Boolean = false) {
        val slot = slots[index]
        slot.job?.cancel()
        slot.isLoading = false
        val before = slot.layer?.let { slot.key }
        val track = key?.let { wanted -> tracks.firstOrNull { it.key == wanted } }
        slot.key = track?.key
        flushTiming()
        synced.put(index, track?.key)
        if (track == null) {
            replace(slot, null)
            if (isChosen) saveChoice()
            return
        }
        if (isChosen) saveChoice()
        slot.job = scope.launch {
            var isShown = false
            var redraw: Job? = null
            val refresh = SubtitleRefresh<SubtitleLayer>(
                load = { at ->
                    calls.getOrPut(track.key) { Mutex() }.withLock {
                        val styled = index == 0 && appearance.keepOriginalStyle && track.key !in plain
                        loader.load(track, styled, synced.timingOf(track.key), at)
                    }
                },
                discard = SubtitleLayer::close,
                position = { synced.timingOf(track.key).trackTime(player.player.currentPosition.coerceAtLeast(0)) },
                now = SystemClock::elapsedRealtime,
            )
            try {
                refresh.run(onSlow = { if (isActive) slot.isLoading = it }) { layer ->
                    // The timing may have been moved while the track was loading.
                    layer.timing = synced.timingOf(track.key)
                    if (isShown) slot.layer?.let(layer::takeOver)
                    layer.show(player.player.currentPosition.coerceAtLeast(0))
                    redraw?.cancel()
                    replace(slot, layer)
                    isShown = true
                    if (layer is StyledLayer) {
                        layer.later?.let { later -> redraw = launch { drawAgain(slot, track.key, layer, later) } }
                        layer.later = null
                    }
                }
            } catch (cancel: CancellationException) {
                throw cancel
            } catch (failure: Exception) {
                // The film goes on; the panel shows what still runs.
                ensureActive()
                if (failure is AppApiException && failure.statusCode == 401) onUnauthorized() else showFailed()
                if (isShown) return@launch
                slot.key = before
                synced.put(index, before)
                if (isChosen) saveChoice()
                if (before == null) {
                    replace(slot, null)
                } else {
                    slot.layer?.timing = synced.timingOf(before)
                    clock.refresh()
                }
            }
        }
    }

    /** The file's fonts came after the track was shown: the same text drawn with them takes the layer's place. */
    private suspend fun drawAgain(slot: Slot, key: String, shown: StyledLayer, later: suspend () -> StyledLayer?) {
        val next = try {
            later()
        } catch (cancel: CancellationException) {
            throw cancel
        } catch (_: Throwable) {
            // What is on screen stays.
            null
        } ?: return
        if (!currentCoroutineContext().isActive || slot.layer !== shown) return next.close()
        next.timing = synced.timingOf(key)
        next.takeOver(shown)
        next.show(player.player.currentPosition.coerceAtLeast(0))
        replace(slot, next)
    }

    private fun showFailed() {
        failedJob?.cancel()
        failedJob = scope.launch {
            hasFailed = true
            delay(FAILED_SHOWN_MS)
            hasFailed = false
        }
    }

    private fun showNoLine() {
        noLineJob?.cancel()
        noLineJob = scope.launch {
            isNoLineNear = true
            delay(NO_LINE_SHOWN_MS)
            isNoLineNear = false
        }
    }

    private fun replace(slot: Slot, layer: SubtitleLayer?) {
        val old = slot.layer
        slot.layer = layer
        clock.show(slots.mapNotNull { it.layer })
        old?.close()
    }

    private fun showPlain(key: String) {
        if (plain.add(key) && slots[0].key == key) show(0, key)
    }

    private fun retime(next: SubtitleSync, save: Boolean = next.timing != synced.state.timing) {
        val key = synced.apply(next) ?: return
        slots[synced.slot].layer?.timing = next.timing
        clock.refresh()
        if (save) saveTiming(key, next)
    }

    private fun saveTiming(key: String, state: SubtitleSync) {
        timingJob?.cancel()
        if (!features.canRemember) return
        val call: suspend () -> Unit = {
            guarded(SubtitleCall.TIMING) {
                if (state.remember && state.timing != SubtitleTiming()) {
                    server.saveTiming(mediaAssetId, key, state.timing.offsetMs, state.timing.tempo)
                } else {
                    server.resetTiming(mediaAssetId, key)
                }
            }
        }
        timingSave = call
        timingJob = saves.launch {
            delay(TIMING_REST_MS)
            timingSave = null
            call()
        }
    }

    private fun flushTiming() {
        val pending = timingSave ?: return
        timingSave = null
        timingJob?.cancel()
        saves.launch { pending() }
    }

    private fun saveChoice() {
        if (!features.keepsChoice) return
        choiceJob?.cancel()
        val key = slots[0].key
        val secondKey = slots[1].key
        choiceJob = saves.launch { guarded(SubtitleCall.CHOICE) { server.saveChoice(mediaAssetId, key, secondKey) } }
    }

    private suspend fun guarded(call: SubtitleCall, block: suspend () -> Unit) {
        try {
            block()
        } catch (cancel: CancellationException) {
            throw cancel
        } catch (failure: Exception) {
            if (failure is AppApiException && failure.statusCode == 401) onUnauthorized()
            features = features.after(call, failure)
        }
    }

    private fun search(language: String) {
        searchJob?.cancel()
        search = SubtitleSearch(SearchStatus.RUNNING)
        searchJob = scope.launch {
            search = try {
                SubtitleSearch(SearchStatus.DONE, server.search(mediaAssetId, language))
            } catch (cancel: CancellationException) {
                throw cancel
            } catch (failure: Exception) {
                if (failure is AppApiException && failure.statusCode == 401) onUnauthorized()
                features = features.after(SubtitleCall.SEARCH, failure)
                val limited = failure is AppApiException && failure.statusCode == 429
                SubtitleSearch(if (limited) SearchStatus.LIMITED else SearchStatus.FAILED)
            }
        }
    }

    private fun download(offerId: String) {
        if (search.downloading != null) return
        searchJob?.cancel()
        search = search.copy(status = SearchStatus.DONE, downloading = offerId)
        searchJob = scope.launch {
            try {
                val key = server.download(mediaAssetId, offerId)
                take(extras.tracks(mediaAssetId))
                chooseFirst(key)
                search = SubtitleSearch()
                downloaded += 1
            } catch (cancel: CancellationException) {
                throw cancel
            } catch (failure: Exception) {
                if (failure is AppApiException && failure.statusCode == 401) onUnauthorized()
                val limited = failure is AppApiException && failure.statusCode == 429
                search = search.copy(status = if (limited) SearchStatus.LIMITED else SearchStatus.DOWNLOAD_FAILED, downloading = null)
            }
        }
    }
}
