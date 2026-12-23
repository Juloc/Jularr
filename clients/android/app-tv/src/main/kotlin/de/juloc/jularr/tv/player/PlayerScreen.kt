package de.juloc.jularr.tv.player

import android.net.Uri
import androidx.activity.compose.BackHandler
import androidx.annotation.OptIn
import androidx.compose.foundation.background
import androidx.compose.foundation.focusable
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.input.key.Key
import androidx.compose.ui.input.key.KeyEventType
import androidx.compose.ui.input.key.key
import androidx.compose.ui.input.key.onPreviewKeyEvent
import androidx.compose.ui.input.key.type
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.unit.dp
import androidx.media3.common.C
import androidx.media3.common.PlaybackException
import androidx.media3.common.PlaybackParameters
import androidx.media3.common.Player
import androidx.media3.common.TrackSelectionOverride
import androidx.media3.common.Tracks
import androidx.media3.common.util.UnstableApi
import androidx.media3.exoplayer.ExoPlaybackException
import androidx.tv.material3.Text
import de.juloc.jularr.core.api.playbackextras.TvV1PlaybackChapter
import de.juloc.jularr.core.model.ClientMediaSegment
import de.juloc.jularr.tv.remote.RemotePlayerPage
import de.juloc.jularr.core.player.JularrMedia3Player
import de.juloc.jularr.tv.R
import de.juloc.jularr.tv.TvLoadingCircle
import de.juloc.jularr.tv.TvPlaybackFailure
import de.juloc.jularr.tv.TvPlayerDesignLoader
import de.juloc.jularr.tv.subtitles.TvSubtitles
import de.juloc.jularr.tv.tvString
import kotlinx.coroutines.delay

private const val NEXT_EPISODE_SECONDS = 8
private const val PREVIEW_COMMIT_MS = 1_200L

/** What the screen shows of this video. */
internal data class PlayerMedia(
    val title: String,
    /** "Staffel 2 · Folge 4 · name"; empty for a film. */
    val line: String,
    val skipSegments: List<ClientMediaSegment> = emptyList(),
    val creditsStartMs: Long? = null,
    val chapters: List<TvV1PlaybackChapter> = emptyList(),
    val thumbnails: PlayerThumbnails? = null,
    val hasPrevious: Boolean = false,
    val hasNext: Boolean = false,
    /** "Folge 5 · name" of the next episode. */
    val nextLine: String = "",
    val nextThumbnails: PlayerThumbnails? = null,
    /** What runs, for the phone remote. */
    val mediaAssetId: Long? = null,
    val workId: Long? = null,
)

/** What the screen asks of the host; everything that needs the server happens there. */
internal interface PlayerHost {
    fun exit(completed: Boolean)
    fun previousEpisode()
    fun nextEpisode(completed: Boolean)
    fun ended()
    fun failed(failure: TvPlaybackFailure)
    fun soundUnplayable()
    fun position(positionMs: Long, durationMs: Long)
    fun speedChosen(speed: Float)
    fun activate(action: RowAction, positionMs: Long)
    fun adjust(action: RowAction, direction: Int, repeat: Int)
}

/**
 * The player's picture and remote handling. Only this box takes focus: every key goes through [PlayerLogic], so the
 * remote never depends on where Compose would move a focus, and nothing is laid out just to be navigable.
 */
@OptIn(UnstableApi::class)
@Composable
internal fun PlayerScreen(
    player: JularrMedia3Player,
    media: PlayerMedia,
    panelData: PanelData,
    subtitles: TvSubtitles,
    restarting: Boolean,
    speeds: List<Float>,
    /** The viewer's speed, else the profile's; null until it is known. */
    defaultSpeed: Float?,
    /** The stream that is open; the speed is set again on each. */
    session: String?,
    host: PlayerHost,
    companionVisible: Boolean = false,
    onCloseCompanion: () -> Unit = {},
    companionOverlay: (@Composable () -> Unit)? = null,
) {
    val context = LocalContext.current
    val autoHideMs = remember { TvPlayerDesignLoader.load(context).controlsAutoHideMs }
    val seek = remember { TvPlayerDesignLoader.load(context).seek }
    val prefs = remember { PlayerPrefs(context.applicationContext) }
    val currentHost by rememberUpdatedState(host)
    val root = remember { FocusRequester() }

    var ui by remember { mutableStateOf(PlayerUi(controls = true)) }
    var activity by remember { mutableIntStateOf(0) }
    var isPlaying by remember { mutableStateOf(player.player.isPlaying) }
    var ended by remember { mutableStateOf(false) }
    var buffering by remember { mutableStateOf(player.player.playbackState != Player.STATE_READY) }
    // Until the first picture is ready there is nothing to control: BACK leaves at once.
    var opening by remember { mutableStateOf(buffering) }
    var positionMs by remember { mutableLongStateOf(player.player.currentPosition.coerceAtLeast(0)) }
    var durationMs by remember { mutableLongStateOf(player.player.duration.takeIf { it > 0 } ?: 0L) }
    var speed by remember { mutableStateOf(player.player.playbackParameters.speed) }
    var videoHeight by remember { mutableIntStateOf(player.player.videoSize.height) }
    var countdown by remember { mutableStateOf<Int?>(null) }

    LaunchedEffect(player, defaultSpeed, session) {
        val known = defaultSpeed ?: return@LaunchedEffect
        val wanted = PlayerLogic.offeredSpeed(known, speeds)
        player.player.setPlaybackParameters(PlaybackParameters(wanted))
        speed = wanted
    }
    // The server's session names the sound track. A file that carries several is switched to it here.
    val audioKeys = panelData.tracks.filter { it.isAudio }.map { it.key }
    val audio by rememberUpdatedState(audioKeys to panelData.selectedAudio)
    LaunchedEffect(player, audio) { selectAudio(player.player, audio.first, audio.second) }

    DisposableEffect(player) {
        fun read() {
            positionMs = player.player.currentPosition.coerceAtLeast(0)
            durationMs = player.player.duration.takeIf { it > 0 } ?: durationMs
        }
        var refused: Uri? = null
        // A picture no decoder takes (Dolby Vision profile 5) raises no error: the sound would run over a black screen.
        fun checkPicture(tracks: Tracks) {
            // Sound that no decoder and no output takes raises no error either.
            if (tracks.containsType(C.TRACK_TYPE_AUDIO) && !tracks.isTypeSupported(C.TRACK_TYPE_AUDIO, true)) currentHost.soundUnplayable()
            if (!tracks.containsType(C.TRACK_TYPE_VIDEO) || tracks.isTypeSupported(C.TRACK_TYPE_VIDEO, true)) return
            val stream = player.player.currentMediaItem?.localConfiguration?.uri ?: return
            if (stream == refused) return
            refused = stream
            val format = tracks.groups.first { it.type == C.TRACK_TYPE_VIDEO }.getTrackFormat(0)
            currentHost.failed(TvPlaybackFailure(PlaybackException.ERROR_CODE_DECODING_FORMAT_UNSUPPORTED, format.sampleMimeType))
        }
        val listener = object : Player.Listener {
            override fun onIsPlayingChanged(value: Boolean) {
                isPlaying = value
                read()
                currentHost.position(positionMs, durationMs)
            }

            override fun onPlaybackParametersChanged(playbackParameters: PlaybackParameters) {
                speed = playbackParameters.speed
            }

            override fun onPlaybackStateChanged(playbackState: Int) {
                read()
                buffering = playbackState == Player.STATE_BUFFERING
                if (playbackState == Player.STATE_READY) {
                    opening = false
                    ended = false
                }
                if (playbackState == Player.STATE_ENDED) {
                    ended = true
                    currentHost.position(positionMs, durationMs)
                    currentHost.ended()
                }
            }

            override fun onPositionDiscontinuity(oldPosition: Player.PositionInfo, newPosition: Player.PositionInfo, reason: Int) {
                positionMs = newPosition.positionMs.coerceAtLeast(0)
                durationMs = player.player.duration.takeIf { it > 0 } ?: durationMs
                currentHost.position(positionMs, durationMs)
            }

            override fun onTracksChanged(tracks: Tracks) {
                selectAudio(player.player, audio.first, audio.second)
                checkPicture(tracks)
            }

            override fun onPlayerError(error: PlaybackException) {
                val format = (error as? ExoPlaybackException)?.rendererFormat
                currentHost.failed(TvPlaybackFailure(error.errorCode, format?.sampleMimeType))
            }
        }
        player.player.addListener(listener)
        checkPicture(player.player.currentTracks)
        onDispose { player.player.removeListener(listener) }
    }

    LaunchedEffect(player, isPlaying) {
        while (isPlaying) {
            positionMs = player.player.currentPosition.coerceAtLeast(0)
            durationMs = player.player.duration.takeIf { it > 0 } ?: durationMs
            currentHost.position(positionMs, durationMs)
            delay(500)
        }
    }

    val skipSegment = PlayerLogic.activeSkipSegment(media.skipSegments, positionMs)
    val chapterStarts = remember(media.chapters) { media.chapters.map { it.startMs } }
    val data = panelData.copy(positionMs = positionMs, videoHeight = videoHeight, speed = speed, speeds = speeds,
        format = prefs.format)
    fun panelRows() = ui.panel?.let { PlayerPanels.rows(it.id, data) }.orEmpty()

    fun play() {
        if (player.player.playbackState == Player.STATE_ENDED) player.player.seekTo(0)
        player.player.play()
    }

    fun seekTo(target: Long) {
        val duration = player.player.duration.takeIf { it > 0 } ?: durationMs
        positionMs = if (duration > 0) target.coerceIn(0L, duration) else target.coerceAtLeast(0L)
        player.player.seekTo(positionMs)
    }

    fun apply(step: PlayerStep) {
        val cardWasUp = ui.endCard != null
        ui = step.ui
        for (effect in step.effects) {
            when (effect) {
                PlayerEffect.TogglePlayback -> if (player.player.isPlaying) player.player.pause() else play()
                PlayerEffect.Play -> play()
                PlayerEffect.Pause -> player.player.pause()
                is PlayerEffect.SeekTo -> seekTo(effect.positionMs)
                PlayerEffect.SkipSegment -> skipSegment?.let { seekTo(it.endMs) }
                PlayerEffect.PreviousEpisode -> currentHost.previousEpisode()
                PlayerEffect.NextEpisode -> currentHost.nextEpisode(completed = step.ui.endCard != null)
                PlayerEffect.Exit -> currentHost.exit(completed = ended)
                is PlayerEffect.Activate -> when (val action = effect.action) {
                    is RowAction.Speed -> {
                        player.player.setPlaybackParameters(PlaybackParameters(action.speed))
                        currentHost.speedChosen(action.speed)
                    }
                    is RowAction.Format -> prefs.chooseFormat(action.format)
                    else -> currentHost.activate(action, player.player.currentPosition.coerceAtLeast(0))
                }
                is PlayerEffect.Adjust -> currentHost.adjust(effect.action, effect.direction, effect.repeat)
            }
        }
        // Over the last frame there are no credits left to watch: saying no to the next episode leaves.
        if (cardWasUp && ui.endCard == null && ended) currentHost.exit(completed = true)
    }

    fun context() = PlayerContext(
        positionMs = positionMs,
        durationMs = durationMs,
        backMs = seek.backMs,
        forwardMs = seek.forwardMs,
        hasPrevious = media.hasPrevious,
        hasNext = media.hasNext,
        chapterStarts = chapterStarts,
        skipVisible = skipSegment != null,
        rows = panelRows(),
    )

    fun press(key: PlayerKey, repeat: Int = 0) {
        activity += 1
        apply(PlayerLogic.key(ui, key, context(), repeat))
    }

    val cardDue = PlayerLogic.endCardDue(media.hasNext, ended, media.creditsStartMs, positionMs, ui.creditsWatched)
    LaunchedEffect(cardDue) {
        ui = if (cardDue) {
            ui.copy(endCard = EndCardButton.PLAY_NEXT, controls = false, panels = emptyList(), chapter = null, previewMs = null)
        } else {
            ui.copy(endCard = null)
        }
    }
    // Back before the credits, the card may come again.
    val beforeCredits = media.creditsStartMs?.let { positionMs < it } == true
    LaunchedEffect(beforeCredits) { if (beforeCredits) ui = ui.copy(creditsWatched = false) }

    LaunchedEffect(ui.endCard != null, panelData.autoplayNext, isPlaying || ended) {
        countdown = null
        if (ui.endCard != null && panelData.autoplayNext && (isPlaying || ended)) {
            for (second in NEXT_EPISODE_SECONDS downTo 1) {
                countdown = second
                delay(1_000)
            }
            currentHost.nextEpisode(completed = true)
        }
    }

    LaunchedEffect(ui, isPlaying, activity) {
        delay(autoHideMs)
        ui = PlayerLogic.autoHide(ui, isPlaying)
    }
    LaunchedEffect(ui.previewMs) {
        if (ui.previewMs != null) {
            delay(PREVIEW_COMMIT_MS)
            apply(PlayerLogic.commitPreview(ui))
        }
    }
    // A downloaded track is on screen: the search has done its work.
    val downloadedBefore = remember(subtitles) { subtitles.downloaded }
    LaunchedEffect(subtitles.downloaded) {
        if (subtitles.downloaded > downloadedBefore) ui = ui.copy(panels = emptyList())
    }
    LaunchedEffect(companionVisible) { if (!companionVisible) runCatching { root.requestFocus() } }
    RemotePlayerPage(media, data, isPlaying, durationMs, onEffect = { apply(PlayerStep(ui, listOf(it))) }, onLeave = { currentHost.exit(completed = false) })

    BackHandler {
        when {
            companionVisible -> onCloseCompanion()
            opening -> currentHost.exit(completed = false)
            else -> {
                activity += 1
                apply(PlayerLogic.back(ui, ended))
            }
        }
    }

    Box(
        Modifier
            .fillMaxSize()
            .background(Color.Black)
            .onPreviewKeyEvent { event ->
                if (companionVisible || event.type != KeyEventType.KeyDown) return@onPreviewKeyEvent false
                val repeat = event.nativeKeyEvent.repeatCount
                when (event.key) {
                    Key.DirectionLeft, Key.MediaRewind -> {
                        if (event.key == Key.MediaRewind && ui.panels.isEmpty() && ui.chapter == null) ui = ui.copy(focus = PlayerFocus.BAR)
                        press(PlayerKey.LEFT, repeat)
                    }
                    Key.DirectionRight, Key.MediaFastForward -> {
                        if (event.key == Key.MediaFastForward && ui.panels.isEmpty() && ui.chapter == null) ui = ui.copy(focus = PlayerFocus.BAR)
                        press(PlayerKey.RIGHT, repeat)
                    }
                    Key.DirectionUp -> press(PlayerKey.UP)
                    Key.DirectionDown -> press(PlayerKey.DOWN)
                    // A held OK must not press twice.
                    Key.DirectionCenter, Key.Enter, Key.NumPadEnter -> if (repeat == 0) press(PlayerKey.OK)
                    Key.MediaPlayPause -> if (repeat == 0) press(PlayerKey.PLAY_PAUSE)
                    Key.MediaPlay -> press(PlayerKey.PLAY)
                    Key.MediaPause -> press(PlayerKey.PAUSE)
                    Key.MediaNext -> if (media.hasNext) currentHost.nextEpisode(completed = false)
                    Key.MediaPrevious -> if (media.hasPrevious) currentHost.previousEpisode()
                    else -> return@onPreviewKeyEvent false
                }
                true
            }
            .focusRequester(root)
            .focusable(),
    ) {
        // Beside a subtitle panel the controls give way, so that the lines show where they will be.
        val subtitlePanel = ui.panel?.id?.takeIf { it.isAboutSubtitles }
        // Also over its sub-lists, the track that is not moved steps back.
        val isSyncing = ui.panels.any { it.id == PanelId.SUBTITLE_SYNC }
        LaunchedEffect(subtitles, isSyncing) { if (!isSyncing) subtitles.syncPanelClosed() }
        PlayerVideo(
            player = player,
            subtitles = subtitles,
            format = prefs.format,
            subtitleFloor = if (ui.controls && subtitlePanel == null) PlayerDimens.SubtitleBottomWithControls else 0.dp,
            subtitleEnd = subtitlePanel?.let(::panelWidth) ?: 0.dp,
            onHeight = { videoHeight = it },
            dimmed = subtitles.unmoved.takeIf { isSyncing },
        )

        if (buffering || restarting) TvLoadingCircle(PlayerColors.Spinner, Modifier.align(Alignment.Center))

        val card = ui.endCard
        when {
            card != null -> PlayerEndCard(media.nextLine, countdown, NEXT_EPISODE_SECONDS, media.nextThumbnails, card)
            ui.controls && subtitlePanel == null -> {
                val idle = ui.panels.isEmpty() && ui.chapter == null
                val focus = ui.focus.takeIf { idle }
                val shownPosition = ui.previewMs
                val barCentre = if (ui.chapter != null) PlayerDimens.BarCentreAboveChapters else PlayerDimens.BarCentre
                // The bar's canvas is centred on this line; the times hang under it.
                val barBottom = barCentre - PlayerDimens.BarTouchHeight / 2 - PlayerDimens.TimeHeight
                Box(
                    Modifier.align(Alignment.BottomCenter).fillMaxWidth().height(barCentre + 70.dp).background(PlayerColors.BottomShade),
                )
                PlayerHeader(media.title, media.line, backFocused = focus == PlayerFocus.BACK)
                PlayerBar(
                    position = { shownPosition ?: positionMs },
                    durationMs = durationMs,
                    chapterStarts = chapterStarts,
                    focused = focus == PlayerFocus.BAR,
                    modifier = Modifier.align(Alignment.BottomCenter).padding(bottom = barBottom),
                )
                if (ui.chapter != null) {
                    val running = media.chapters.getOrNull(PlayerLogic.chapterAt(chapterStarts, positionMs))
                    if (running != null) {
                        val place = tvString(R.string.tv_player_chapter_of, (running.chapterIndex + 1).toString(), media.chapters.size.toString())
                        Text(
                            listOfNotNull(place, PlayerLogic.ownChapterTitle(running.title)).joinToString(" · "),
                            modifier = Modifier.align(Alignment.BottomStart).padding(start = PlayerDimens.Edge, bottom = barCentre + 10.dp),
                            color = PlayerColors.Text,
                            fontSize = PlayerDimens.LineSize,
                        )
                    }
                    PlayerChapterRow(
                        chapters = media.chapters,
                        focused = ui.chapter ?: 0,
                        positionMs = positionMs,
                        thumbnails = media.thumbnails,
                        modifier = Modifier.align(Alignment.BottomCenter).padding(bottom = 12.dp),
                    )
                } else {
                    PlayerButtons(
                        row = PlayerLogic.bottomRow(media.hasPrevious, media.hasNext),
                        focus = focus,
                        isPlaying = isPlaying,
                        modifier = Modifier.align(Alignment.BottomCenter).padding(bottom = PlayerDimens.ButtonsCentre - PlayerDimens.PlaySize / 2),
                    )
                }
                if (shownPosition != null) {
                    PlayerSeekPreview(
                        thumbnails = media.thumbnails,
                        previewMs = shownPosition,
                        durationMs = durationMs,
                        chapterName = media.chapters.getOrNull(PlayerLogic.chapterAt(chapterStarts, shownPosition))?.let { chapterName(it) },
                        modifier = Modifier.align(Alignment.BottomCenter).padding(bottom = barCentre + PlayerDimens.PreviewGap),
                    )
                }
            }
        }

        if (skipSegment != null && card == null && ui.panels.isEmpty() && ui.chapter == null && ui.previewMs == null) {
            PlayerSkipPill(
                text = tvString(PlayerLogic.skipLabelRes(skipSegment.kind)),
                focused = !ui.controls || ui.focus == PlayerFocus.SKIP,
                modifier = Modifier.align(Alignment.BottomEnd).padding(
                    end = PlayerDimens.Edge,
                    bottom = if (ui.controls) PlayerDimens.PillBottom else PlayerDimens.PillBottomHidden,
                ),
            )
        }

        ui.panel?.let { page ->
            val rows = panelRows()
            PlayerPanel(page.id, rows, PlayerLogic.panelRow(page, rows))
        }

        companionOverlay?.let { overlay ->
            Box(Modifier.align(Alignment.Center)) { overlay() }
        }
    }
}

@OptIn(UnstableApi::class)
private fun selectAudio(player: Player, serverKeys: List<String>, chosen: String?) {
    val groups = player.currentTracks.groups.filter { it.type == C.TRACK_TYPE_AUDIO }
    val builder = player.trackSelectionParameters.buildUpon().clearOverridesOfType(C.TRACK_TYPE_AUDIO)
    PlayerLogic.audioGroup(serverKeys, chosen, groups.size)?.let {
        builder.addOverride(TrackSelectionOverride(groups[it].mediaTrackGroup, 0))
    }
    val wanted = builder.build()
    if (wanted != player.trackSelectionParameters) player.trackSelectionParameters = wanted
}
