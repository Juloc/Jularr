package de.juloc.jularr.tv

import android.net.Uri
import androidx.media3.common.C
import androidx.media3.common.MediaItem
import androidx.media3.common.MimeTypes
import androidx.media3.common.Player
import java.io.File
import androidx.annotation.OptIn
import androidx.activity.compose.BackHandler
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.ui.platform.LocalContext
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.LifecycleEventObserver
import androidx.lifecycle.compose.LocalLifecycleOwner
import androidx.media3.common.util.UnstableApi
import androidx.tv.material3.Button
import androidx.tv.material3.MaterialTheme
import androidx.tv.material3.Text
import de.juloc.jularr.core.api.AppApiException
import de.juloc.jularr.core.api.DeviceTokenStore
import de.juloc.jularr.core.api.playback.HttpTvPlaybackV1Client
import de.juloc.jularr.core.api.playback.TvPlaybackV1Client
import de.juloc.jularr.core.api.playback.TvPlaybackV1Plan
import de.juloc.jularr.core.api.playback.HttpTvCompanionV1Client
import de.juloc.jularr.core.api.playback.TvCompanionV1Client
import de.juloc.jularr.core.api.playback.TvCompanionInvitationV1
import de.juloc.jularr.core.api.playback.TvCompanionStateV1
import de.juloc.jularr.core.api.tvlegacy.HttpTvV1LegacyFeaturesClient
import de.juloc.jularr.core.api.tvlegacy.TvV1LegacyFeaturesClient
import de.juloc.jularr.core.api.tvlegacy.TvV1PlaybackAssetInfo
import de.juloc.jularr.core.api.playbackextras.HttpTvV1PlaybackExtrasClient
import de.juloc.jularr.core.api.playbackextras.TvV1PlaybackExtrasClient
import de.juloc.jularr.core.api.playbackextras.TvV1PlaybackChapter
import de.juloc.jularr.core.api.playbackextras.TvV1PlaybackMarker
import de.juloc.jularr.core.api.playbackextras.TvV1PlaybackPreferences
import de.juloc.jularr.core.api.playbackextras.TvV1PlaybackTrack
import de.juloc.jularr.core.api.playbackextras.TvV1MarkerKinds
import de.juloc.jularr.core.api.playbackextras.TvV1PlaybackPreferencesUpdate
import de.juloc.jularr.core.api.playbackextras.TvV1SkipModes
import de.juloc.jularr.tv.player.PanelData
import de.juloc.jularr.tv.player.PlayerFormat
import de.juloc.jularr.tv.player.PlayerHost
import de.juloc.jularr.tv.player.PlayerLogic
import de.juloc.jularr.tv.player.PlayerMedia
import de.juloc.jularr.tv.player.PlayerScreen
import de.juloc.jularr.tv.player.PlayerSync
import de.juloc.jularr.tv.player.PlayerThumbnails
import de.juloc.jularr.tv.player.RowAction
import de.juloc.jularr.tv.player.SUBTITLE_ID
import java.net.URLEncoder
import java.math.BigDecimal
import java.math.RoundingMode
import de.juloc.jularr.core.player.JularrMedia3Player
import de.juloc.jularr.core.player.JularrPlaybackMetadata
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeoutOrNull

/**
 * Runs [PlayerScreen] on a server session: the server decides DirectPlay, Remux or HLS Transcode and owns the progress.
 * A change of sound track, quality or audio sync starts a new session at the same second.
 */
@OptIn(UnstableApi::class)
@Composable
internal fun TvV1PlaybackHost(
    origin: String,
    tokenStore: DeviceTokenStore,
    mediaAssetId: Long,
    title: String,
    onExit: () -> Unit,
    onNavigateAsset: (TvV1PlaybackAssetInfo) -> Unit,
    onUnauthorized: () -> Unit,
    launchId: String? = null,
    createClient: (String, DeviceTokenStore) -> TvPlaybackV1Client = { server, tokens ->
        HttpTvPlaybackV1Client(server, tokens)
    },
) {
    val context = LocalContext.current
    val failedCodecFiles = remember(context) { TvJsonFiles(File(context.filesDir, "playback")) }
    // The time of the last update, so that every new build tries the formats again.
    val appVersion = remember(context) { context.packageManager.getPackageInfo(context.packageName, 0).lastUpdateTime }
    val player = remember(context) { JularrMedia3Player(context.applicationContext) }
    val api = remember(origin, tokenStore) { createClient(origin, tokenStore) }
    val extras: TvV1PlaybackExtrasClient = remember(origin, tokenStore) {
        HttpTvV1PlaybackExtrasClient(origin, tokenStore)
    }
    val legacy: TvV1LegacyFeaturesClient = remember(origin, tokenStore) {
        HttpTvV1LegacyFeaturesClient(origin, tokenStore)
    }
    val companion: TvCompanionV1Client = remember(origin, tokenStore) {
        HttpTvCompanionV1Client(origin, tokenStore)
    }
    val scope = rememberCoroutineScope()
    var plan by remember(mediaAssetId) { mutableStateOf<TvPlaybackV1Plan?>(null) }
    var loading by remember(mediaAssetId) { mutableStateOf(true) }
    /** The text of the error page. */
    var error by remember(mediaAssetId) { mutableStateOf<Int?>(null) }
    /** Which try of how many, while the server wakes its storage. */
    var storageWake by remember(mediaAssetId) { mutableStateOf<Pair<Int, Int>?>(null) }
    var retry by remember(mediaAssetId) { mutableStateOf(0) }
    var finishing by remember(mediaAssetId) { mutableStateOf(false) }
    var convertedOnce by remember(mediaAssetId) { mutableStateOf(false) }
    /** The running session asked for surround sound. */
    var surround by remember(mediaAssetId) { mutableStateOf(false) }
    var playbackPreferences by remember(mediaAssetId) { mutableStateOf<TvV1PlaybackPreferences?>(null) }
    var chosenSpeed by remember(mediaAssetId) { mutableStateOf<Float?>(null) }
    val wantedSpeed = chosenSpeed ?: playbackPreferences?.speed?.toFloat()
    val otherSpeed = PlayerLogic.offeredSpeed(wantedSpeed ?: 1f, SPEEDS) != 1f
    /** Whether the running session was asked for a speed other than 1x, and whether the speed changes what is asked. */
    var sessionOtherSpeed by remember(mediaAssetId) { mutableStateOf(false) }
    var speedMatters by remember(mediaAssetId) { mutableStateOf(false) }
    /** The session whose stream the player has open. */
    var openedSession by remember(mediaAssetId) { mutableStateOf<String?>(null) }
    var positionMs by remember(mediaAssetId) { mutableStateOf(0L) }
    var durationMs by remember(mediaAssetId) { mutableStateOf<Long?>(null) }
    var companionVisible by remember(mediaAssetId) { mutableStateOf(false) }
    var companionEnabled by remember(mediaAssetId) { mutableStateOf(false) }
    var companionBusy by remember(mediaAssetId) { mutableStateOf(false) }
    var companionInvitation by remember(mediaAssetId) { mutableStateOf<TvCompanionInvitationV1?>(null) }
    var companionError by remember(mediaAssetId) { mutableStateOf<Int?>(null) }
    var markers by remember(mediaAssetId) { mutableStateOf<List<TvV1PlaybackMarker>>(emptyList()) }
    var chapters by remember(mediaAssetId) { mutableStateOf<List<TvV1PlaybackChapter>>(emptyList()) }
    var thumbnails by remember(mediaAssetId) { mutableStateOf<PlayerThumbnails?>(null) }
    var nextThumbnails by remember(mediaAssetId) { mutableStateOf<PlayerThumbnails?>(null) }
    var currentAsset by remember(mediaAssetId) { mutableStateOf<TvV1PlaybackAssetInfo?>(null) }
    val sync = remember(mediaAssetId) { PlayerSync() }
    var quality by remember(mediaAssetId) { mutableStateOf<Int?>(null) }
    var started by remember(mediaAssetId) { mutableStateOf(false) }
    /** Where the video stood when the session was replaced, and whether it was running. */
    var restartAt by remember(mediaAssetId) { mutableStateOf<Pair<Long, Boolean>?>(null) }
    // A title started from a phone arrives without its name; the asset lookup below supplies it.
    var shownTitle by remember(mediaAssetId, title) { mutableStateOf(title) }
    var previousAsset by remember(mediaAssetId) { mutableStateOf<TvV1PlaybackAssetInfo?>(null) }
    var nextAsset by remember(mediaAssetId) { mutableStateOf<TvV1PlaybackAssetInfo?>(null) }
    var availableTracks by remember(mediaAssetId) { mutableStateOf<List<TvV1PlaybackTrack>>(emptyList()) }
    var selectedAudioKey by remember(mediaAssetId) { mutableStateOf<String?>(null) }
    var audioStreamIndex by remember(mediaAssetId) { mutableStateOf<Int?>(null) }
    var selectedSubtitleKey by remember(mediaAssetId) { mutableStateOf<String?>(null) }
    var selectedSubtitleConfig by remember(mediaAssetId) {
        mutableStateOf<MediaItem.SubtitleConfiguration?>(null)
    }
    var subtitleJob by remember(mediaAssetId) { mutableStateOf<Job?>(null) }
    // Done once the tracks and the profile's subtitle are there, or will not come.
    val firstSubtitle = remember(mediaAssetId) { CompletableDeferred<Unit>() }
    // Keep sidecars until the Media3 player is disposed, even across autoplay-next.
    val subtitleFiles = remember(player) { mutableListOf<File>() }

    DisposableEffect(player) {
        onDispose {
            player.player.stop()
            player.close()
            subtitleFiles.forEach { it.delete() }
            subtitleFiles.clear()
        }
    }

    // Outlives the screen, so leaving never waits for the server.
    fun saveInBackground(session: String, position: Long, duration: Long?, isEnded: Boolean, isCompleted: Boolean) =
        TvPlaybackSaves.save(mediaAssetId) {
            try {
                api.update(session, position, duration, isEnded, isCompleted)
            } catch (cancel: CancellationException) {
                throw cancel
            } catch (failure: AppApiException) {
                // A revoked session must return to device pairing.
                if (failure.statusCode == 401) onUnauthorized()
            } catch (_: Exception) {
                // The position of the last heartbeat stays.
            }
        }

    // HOME and standby leave the app without leaving the player: nothing may play or move on unseen.
    val owner = LocalLifecycleOwner.current
    fun onScreen() = owner.lifecycle.currentState.isAtLeast(Lifecycle.State.STARTED)
    val onStop by rememberUpdatedState<() -> Unit> {
        player.player.pause()
        val current = plan
        if (current != null && started && !finishing) {
            saveInBackground(
                current.playbackSessionId,
                player.player.currentPosition.coerceAtLeast(0L),
                player.player.duration.takeIf { it > 0 } ?: current.durationMs,
                isEnded = false,
                isCompleted = false,
            )
        }
    }
    DisposableEffect(owner) {
        val observer = LifecycleEventObserver { _, event -> if (event == Lifecycle.Event.ON_STOP) onStop() }
        owner.lifecycle.addObserver(observer)
        onDispose { owner.lifecycle.removeObserver(observer) }
    }

    LaunchedEffect(mediaAssetId, retry) {
        loading = true
        error = null
        storageWake = null
        try {
            val oldPlan = plan
            if (oldPlan != null) {
                val previousPosition = player.player.currentPosition.coerceAtLeast(0L)
                val previousDuration = player.player.duration.takeIf { it > 0 } ?: oldPlan.durationMs
                // A retry that interrupts another keeps where that one stood, and that it was running.
                val (position, running) = restartAt ?: (previousPosition to player.player.playWhenReady)
                restartAt = position to running
                player.player.pause()
                api.update(
                    oldPlan.playbackSessionId,
                    position,
                    previousDuration,
                    isEnded = true,
                    isCompleted = false,
                )
                plan = null
            }
            val audioSync = sync.request()
            // Back to the file's own sync, or not to be remembered: the server forgets what it kept for this file.
            if (audioSync != null && sync.shown.isNeutral) forgetSync(api, mediaAssetId)
            // The same video may just have been left: its position must be on the server before it is read.
            TvPlaybackSaves.await(mediaAssetId)
            // The codec list and the failed files take a while on a slow TV.
            val (decodable, output) = withContext(Dispatchers.IO) {
                TvV1PlaybackFallback.load(failedCodecFiles, appVersion)
                TvV1PlaybackCapabilities.read() to TvV1PlaybackCapabilities.readOutput(context)
            }
            val stereoOnly = TvV1PlaybackFallback.stereoOnly(mediaAssetId)
            sessionOtherSpeed = otherSpeed
            speedMatters = !stereoOnly && output.passthrough.isNotEmpty()
            val capabilities = TvV1PlaybackCapabilities.claim(decodable, output, stereoOnly, sessionOtherSpeed)
            surround = capabilities.maxAudioChannels != null || capabilities.audioCodecs.any { it in output.passthrough }
            val current = retryWhileStorageWaking(
                start = {
                    api.start(
                        mediaAssetId,
                        TvV1PlaybackFallback.without(capabilities, TvV1PlaybackFallback.excluded(mediaAssetId)),
                        audioStreamIndex,
                        audioSync,
                        quality,
                    )
                },
                onWaiting = { attempt, maximum -> storageWake = attempt to maximum },
            )
            storageWake = null
            // The server may rotate credentials in the session-creation response.
            val credential = checkNotNull(tokenStore.current) { "The device token is no longer valid." }
            val uri = Uri.parse(current.streamUrl)
            check(uri.scheme == "http" || uri.scheme == "https")
            // A moment for the profile's subtitle, so the stream is not opened a second time for it. It waits before the plan
            // is set: with a plan, a subtitle that arrives opens the stream itself.
            if (!started) withTimeoutOrNull(1_000L) { firstSubtitle.await() }
            // Every playback session has its own invitation and command revision.
            // A retry or audio-track change must not reuse a remote from the old session.
            companionEnabled = false
            companionVisible = false
            companionInvitation = null
            companionError = null
            plan = current
            current.audioStreamIndex?.let { selectedAudioKey = "s$it" }
            sync.started(current.audioOffsetMs, current.audioTempo)
            if (audioSync != null && !sync.remember) forgetSync(api, mediaAssetId)
            val startAt = restartAt?.first ?: current.resumePositionMs
            positionMs = startAt
            durationMs = current.durationMs
            player.open(
                uri = uri,
                startPositionMs = startAt,
                playWhenReady = onScreen() && (restartAt?.second ?: true),
                requestHeaders = mapOf("Authorization" to "Bearer $credential"),
                metadata = JularrPlaybackMetadata(mediaAssetId.toString(), shownTitle),
                subtitleConfigurations = selectedSubtitleConfig?.let(::listOf).orEmpty(),
            )
            openedSession = current.playbackSessionId
            restartAt = null
            started = true
        } catch (cancellation: CancellationException) {
            throw cancellation
        } catch (failure: AppApiException) {
            when {
                failure.statusCode == 401 -> onUnauthorized()
                failure.code == "storage_waking" -> error = R.string.tv_playback_storage_waking
                failure.code == "storage_unavailable" -> error = R.string.tv_playback_storage_unavailable
                else -> {
                    if (failure.code == "playback_conversion_unavailable") {
                        TvV1PlaybackFallback.forget(failedCodecFiles, appVersion)
                    }
                    error = R.string.tv_playback_error_text
                }
            }
            // A sync the server cannot play with must not come back with "retry".
            sync.discard()
        } catch (failure: Exception) {
            error = R.string.tv_playback_error_text
        } finally {
            loading = false
        }
    }

    // Passed-through sound plays at 1x only: another speed needs a session with decoded sound, and 1x brings it back.
    LaunchedEffect(otherSpeed, plan?.playbackSessionId) {
        if (plan != null && speedMatters && otherSpeed != sessionOtherSpeed) retry += 1
    }

    // A held key changes the sync many times; the session is replaced once it rests.
    LaunchedEffect(sync.chosen) {
        delay(900L)
        if (sync.chosen != sync.sent) retry += 1
    }

    // Optional real neighbour IDs are fetched and validated independently of the stream.
    // A missing/forbidden route must not be replaced by fake episode-number increments.
    LaunchedEffect(mediaAssetId, legacy) {
        previousAsset = null
        nextAsset = null
        suspend fun findAsset(id: Long?): TvV1PlaybackAssetInfo? {
            if (id == null) return null
            val value = legacy.playbackAsset(id)
            return value.takeIf { it.mediaAssetId == id }
        }
        try {
            val current = findAsset(mediaAssetId)
            currentAsset = current
            if (current != null && title.isBlank()) shownTitle = tvV1PlaybackAssetTitle(current)
            if (current != null) {
                previousAsset = try {
                    findAsset(current.previousMediaAssetId)
                } catch (cancel: CancellationException) {
                    throw cancel
                } catch (failure: AppApiException) {
                    if (failure.statusCode == 401) onUnauthorized()
                    null
                } catch (_: Exception) {
                    null
                }
                nextAsset = try {
                    findAsset(current.nextMediaAssetId)
                } catch (cancel: CancellationException) {
                    throw cancel
                } catch (failure: AppApiException) {
                    if (failure.statusCode == 401) onUnauthorized()
                    null
                } catch (_: Exception) {
                    null
                }
            }
        } catch (cancel: CancellationException) {
            throw cancel
        } catch (failure: AppApiException) {
            if (failure.statusCode == 401) onUnauthorized()
        } catch (_: Exception) {
            // No next/previous controls when actual V1 identity cannot be verified.
        }
    }

    LaunchedEffect(nextAsset?.mediaAssetId) {
        val id = nextAsset?.mediaAssetId ?: return@LaunchedEffect
        nextThumbnails = try {
            PlayerThumbnails(extras.trickplay(id)) { extras.trickplaySheet(id, it) }
        } catch (cancel: CancellationException) {
            throw cancel
        } catch (_: Exception) {
            null // The card then shows the episode without a picture.
        }
    }

    LaunchedEffect(plan, markers, playbackPreferences) {
        if (plan == null) return@LaunchedEffect
        while (isActive) {
            delay(600L)
            if (player.player.isPlaying) {
                val target = TvV1PlayerUiMapping.automaticSkipTarget(
                    player.player.currentPosition.coerceAtLeast(0L),
                    markers, playbackPreferences,
                )
                if (target != null) player.player.seekTo(target)
            }
        }
    }

    // Session heartbeat; never update before the Media3 player has actually started.
    LaunchedEffect(plan, finishing) {
        val active = plan ?: return@LaunchedEffect
        if (finishing) return@LaunchedEffect
        while (isActive) {
            delay(10_000L)
            if (finishing) break
            if (!onScreen()) continue
            try {
                api.update(
                    active.playbackSessionId,
                    player.player.currentPosition.coerceAtLeast(0),
                    player.player.duration.takeIf { it > 0 } ?: active.durationMs,
                    isEnded = false,
                    isCompleted = false,
                )
                // Auth middleware may rotate the bearer with every API response.
                tokenStore.current?.let { credential ->
                    player.updateRequestHeaders(mapOf("Authorization" to "Bearer $credential"))
                }
            } catch (cancel: CancellationException) {
                throw cancel
            } catch (failure: AppApiException) {
                if (failure.statusCode == 401) {
                    onUnauthorized()
                    return@LaunchedEffect
                }
                // Transient progress failures must not replace an otherwise healthy video
                // with an error panel. Retry at the next heartbeat and again on exit.
            } catch (_: Exception) {
                // No alternate/legacy progress endpoint or fabricated success.
            }
        }
    }

    fun openCompanion() {
        val active = plan ?: return
        if (finishing) return
        companionVisible = true
        if (companionInvitation != null || companionBusy) return
        companionBusy = true
        companionError = null
        scope.launch {
            try {
                val issued = companion.createInvitation(active.playbackSessionId)
                if (plan?.playbackSessionId == active.playbackSessionId && !finishing) {
                    companionInvitation = issued
                    companionEnabled = true
                }
            } catch (cancel: CancellationException) {
                throw cancel
            } catch (failure: AppApiException) {
                if (failure.statusCode == 401) onUnauthorized()
                else companionError = R.string.tv_companion_pair_failed
            } catch (_: Exception) {
                companionError = R.string.tv_companion_pair_failed
            } finally {
                companionBusy = false
            }
        }
    }

    fun renewCompanion() {
        if (companionBusy) return
        companionInvitation = null
        openCompanion()
    }

    fun disconnectCompanion() {
        val active = plan ?: return
        if (companionBusy) return
        companionBusy = true
        companionError = null
        scope.launch {
            try {
                if (!companion.revoke(active.playbackSessionId)) {
                    companionError = R.string.tv_companion_disconnect_failed
                } else if (plan?.playbackSessionId == active.playbackSessionId) {
                    companionEnabled = false
                    companionInvitation = null
                    companionVisible = false
                }
            } catch (cancel: CancellationException) {
                throw cancel
            } catch (failure: AppApiException) {
                if (failure.statusCode == 401) onUnauthorized()
                else companionError = R.string.tv_companion_disconnect_failed
            } catch (_: Exception) {
                companionError = R.string.tv_companion_disconnect_failed
            } finally {
                companionBusy = false
            }
        }
    }

    // A playback a phone started ("Play on TV") is linked back once it runs; that phone is then its remote.
    LaunchedEffect(plan?.playbackSessionId, launchId) {
        val active = plan ?: return@LaunchedEffect
        val launch = launchId ?: return@LaunchedEffect
        try {
            if (companion.attachLaunch(launch, active.playbackSessionId) && plan?.playbackSessionId == active.playbackSessionId) {
                companionEnabled = true
            }
        } catch (cancel: CancellationException) {
            throw cancel
        } catch (failure: AppApiException) {
            if (failure.statusCode == 401) onUnauthorized()
            // Otherwise the TV still plays; the phone just does not become its remote.
        } catch (_: Exception) {
        }
    }

    // The server owns grants/commands; the TV alone executes them on the real Media3 player.
    // Each command is dispatched at most once and acknowledged only after the player action.
    LaunchedEffect(plan?.playbackSessionId, companionEnabled, finishing) {
        val active = plan ?: return@LaunchedEffect
        if (!companionEnabled || finishing) return@LaunchedEffect
        while (isActive && plan?.playbackSessionId == active.playbackSessionId && !finishing) {
            try {
                val state = companion.readState(active.playbackSessionId)
                val command = companion.nextCommand(active.playbackSessionId)
                if (command == null) {
                    companion.reportState(
                        active.playbackSessionId,
                        TvCompanionStateV1(
                            state.revision,
                            player.player.isPlaying,
                            player.player.currentPosition.coerceAtLeast(0),
                            player.player.duration.takeIf { it > 0 } ?: active.durationMs,
                        ),
                    )
                } else if (plan?.playbackSessionId == active.playbackSessionId && !finishing) {
                    val succeeded = try {
                        when (command.action) {
                            // Not while the app is in the background: nobody would see it.
                            "play" -> if (!onScreen()) false else {
                                if (player.player.playbackState == Player.STATE_ENDED) player.player.seekTo(0)
                                player.player.play()
                                // Real TV decoders can buffer for seconds after play().
                                // A requested start is confirmed only once Media3 reports playback.
                                var attempts = 0
                                while (!player.player.isPlaying && attempts < 40 && isActive && !finishing) {
                                    delay(100L)
                                    attempts++
                                }
                                player.player.isPlaying
                            }
                            "pause" -> {
                                player.player.pause()
                                !player.player.isPlaying && !player.player.playWhenReady
                            }
                            "seek" -> {
                                val target = command.positionMs
                                val duration = player.player.duration.takeIf { it > 0 } ?: active.durationMs
                                if (target == null || target < 0 || (duration != null && target > duration)) {
                                    false
                                } else {
                                    player.player.seekTo(target)
                                    // HLS/remote seeks can be asynchronous. Wait for the actual
                                    // player position rather than rejecting a still-pending seek.
                                    var confirmed = false
                                    var attempts = 0
                                    while (!confirmed && attempts < 30 && isActive && !finishing) {
                                        confirmed = kotlin.math.abs(player.player.currentPosition - target) <= 2_000L
                                        if (!confirmed) delay(100L)
                                        attempts++
                                    }
                                    confirmed
                                }
                            }
                            else -> false
                        }
                    } catch (cancel: CancellationException) {
                        throw cancel
                    } catch (_: Exception) {
                        // Report execution failure instead of leaving a command indefinitely pending.
                        false
                    }
                    if (plan?.playbackSessionId != active.playbackSessionId || finishing) return@LaunchedEffect
                    // If a response is lost, do not retry: the backend intentionally never
                    // re-dispatches a delivered command to prevent delayed repeat actions.
                    companion.acknowledge(
                        active.playbackSessionId, command, succeeded,
                        TvCompanionStateV1(
                            command.revision,
                            player.player.isPlaying,
                            player.player.currentPosition.coerceAtLeast(0),
                            player.player.duration.takeIf { it > 0 } ?: active.durationMs,
                        ),
                    )
                }
                companionError = null
            } catch (cancel: CancellationException) {
                throw cancel
            } catch (failure: AppApiException) {
                if (failure.statusCode == 401) {
                    onUnauthorized()
                    return@LaunchedEffect
                }
                if (failure.statusCode == 403 || failure.statusCode == 404 || failure.statusCode == 410) {
                    // A revoked/ended session must not keep polling or display a stale QR.
                    companionEnabled = false
                    companionInvitation = null
                    companionError = R.string.tv_companion_ended
                    return@LaunchedEffect
                }
                // Revision conflicts and temporary connection problems are recoverable.
                // Never substitute a legacy cookie-based companion endpoint.
                companionError = R.string.tv_companion_unreachable
            } catch (_: Exception) {
                companionError = R.string.tv_companion_unreachable
            }
            delay(2_000L)
        }
    }

    fun selectAudioTrack(key: String): Boolean {
        val track = availableTracks.firstOrNull { it.key == key && it.isAudio && it.isSupported }
            ?: return false
        if (!key.startsWith("s")) return false
        val index = key.drop(1).toIntOrNull() ?: return false
        if (index < 0 || finishing) return false
        if (key != selectedAudioKey) {
            selectedAudioKey = key
            audioStreamIndex = index
            retry += 1 // Server chooses the audio stream when creating a new session.
        }
        return true
    }

    fun selectSubtitleTrack(key: String?): Boolean {
        if (finishing) return false
        val track = key?.let { requested ->
            availableTracks.firstOrNull {
                it.key == requested && it.isSubtitle && it.isSupported
            } ?: return false
        }
        // The newest choice counts, however slowly the one before arrives.
        subtitleJob?.cancel()
        subtitleJob = scope.launch {
            try {
                val configuration = if (track == null) null else {
                    val vtt = extras.subtitleVtt(mediaAssetId, track.key)
                    val file = File.createTempFile("jularr-tv-sub-$mediaAssetId-", ".vtt", context.cacheDir)
                    subtitleFiles.add(file)
                    withContext(Dispatchers.IO) { file.writeText(vtt, Charsets.UTF_8) }
                    MediaItem.SubtitleConfiguration.Builder(Uri.fromFile(file))
                        .setMimeType(MimeTypes.TEXT_VTT)
                        .setId(SUBTITLE_ID)
                        .setLanguage(track.language)
                        .setSelectionFlags(C.SELECTION_FLAG_DEFAULT)
                        .build()
                }
                selectedSubtitleConfig = configuration
                selectedSubtitleKey = key
                val current = plan ?: return@launch
                val position = player.player.currentPosition.coerceAtLeast(0L)
                val wasPlaying = player.player.playWhenReady
                val credential = tokenStore.current ?: return@launch
                player.open(
                    uri = Uri.parse(current.streamUrl),
                    startPositionMs = position,
                    playWhenReady = wasPlaying,
                    requestHeaders = mapOf("Authorization" to "Bearer $credential"),
                    metadata = JularrPlaybackMetadata(mediaAssetId.toString(), shownTitle),
                    subtitleConfigurations = configuration?.let(::listOf).orEmpty(),
                )
            } catch (cancel: CancellationException) {
                throw cancel
            } catch (failure: Exception) {
                if (failure is AppApiException && failure.statusCode == 401) onUnauthorized()
                // The film goes on; the panel shows what still runs, and nothing when none does.
                else if (selectedSubtitleConfig == null) selectedSubtitleKey = null
            }
        }
        return true
    }

    // Optional extra endpoints are independent and load side by side. Missing metadata never prevents video playback.
    LaunchedEffect(mediaAssetId, extras) {
        suspend fun loadedOrUnauthorized(block: suspend () -> Unit) {
            try {
                block()
            } catch (cancel: CancellationException) {
                throw cancel
            } catch (failure: AppApiException) {
                if (failure.statusCode == 401) onUnauthorized()
                // 403/404 are genuine unavailable feature states; no fake metadata.
            } catch (_: Exception) {
                // Optional UI metadata failure must not prevent the real stream.
            }
        }
        launch { loadedOrUnauthorized { playbackPreferences = extras.preferences() } }
        launch { loadedOrUnauthorized { markers = extras.markers(mediaAssetId) } }
        launch { loadedOrUnauthorized { chapters = extras.chapters(mediaAssetId) } }
        launch {
            loadedOrUnauthorized {
                val fetched = extras.tracks(mediaAssetId)
                availableTracks = fetched
                if (selectedAudioKey == null) selectedAudioKey =
                    fetched.firstOrNull { it.isAudio && it.isSelected }?.key
                if (selectedSubtitleKey == null) selectedSubtitleKey =
                    fetched.firstOrNull { it.isSubtitle && it.isSelected }?.key
            }
            // The server's choice from the profile is shown from the start, as the panel says it is.
            val key = selectedSubtitleKey
            if (key != null && selectedSubtitleConfig == null && !selectSubtitleTrack(key)) selectedSubtitleKey = null
            subtitleJob?.join()
            firstSubtitle.complete(Unit)
        }
        launch {
            loadedOrUnauthorized {
                thumbnails = PlayerThumbnails(extras.trickplay(mediaAssetId)) { extras.trickplaySheet(mediaAssetId, it) }
            }
        }
    }

    fun completePlayback(completed: Boolean, navigateTo: TvV1PlaybackAssetInfo? = null) {
        if (finishing) return
        finishing = true
        subtitleJob?.cancel()
        val current = plan
        val finalPosition = player.player.currentPosition.coerceAtLeast(0L)
        val finalDuration = player.player.duration.takeIf { it > 0 } ?: durationMs
        player.player.pause()
        player.player.stop()
        if (current != null) {
            saveInBackground(current.playbackSessionId, finalPosition, finalDuration, isEnded = true, isCompleted = completed)
        }
        if (navigateTo != null) onNavigateAsset(navigateTo) else onExit()
    }

    fun savePlaybackPreferences(change: (TvV1PlaybackPreferencesUpdate) -> TvV1PlaybackPreferencesUpdate) {
        val current = playbackPreferences ?: return
        scope.launch {
            try {
                val next = change(current.editable())
                if (extras.savePreferences(next)) {
                    playbackPreferences = current.copy(
                        autoplayNext = next.autoplayNext,
                        introSkipModeTypeId = next.introSkipModeTypeId,
                        outroSkipModeTypeId = next.outroSkipModeTypeId,
                    )
                }
            } catch (cancel: CancellationException) {
                throw cancel
            } catch (failure: AppApiException) {
                if (failure.statusCode == 401) onUnauthorized()
            } catch (_: Exception) {
                // The row keeps the old value, so the viewer sees that it was not saved.
            }
        }
    }

    fun savePosition(position: Long, duration: Long) {
        positionMs = position
        if (duration > 0) durationMs = duration
    }

    val host = object : PlayerHost {
        override fun exit(completed: Boolean) = completePlayback(completed = completed)

        override fun previousEpisode() {
            previousAsset?.let { completePlayback(completed = false, navigateTo = it) }
        }

        override fun nextEpisode(completed: Boolean) {
            nextAsset?.let { completePlayback(completed = completed, navigateTo = it) }
        }

        override fun ended() {
            // With a next episode the screen offers it first.
            if (nextAsset == null) completePlayback(completed = true)
        }

        override fun position(positionMs: Long, durationMs: Long) {
            savePosition(positionMs, durationMs)
        }

        override fun soundUnplayable() {
            // Nothing on this TV takes the sound and no error comes: the film would run silent.
            if (!surround) return
            surround = false
            TvV1PlaybackFallback.rememberStereo(mediaAssetId)
            retry += 1
        }

        override fun failed(failure: TvPlaybackFailure) {
            val next = TvV1PlaybackFallback.decide(failure, alreadyRetried = convertedOnce, surround = surround)
            if (next == TvPlaybackFallback.RetryStereo) {
                TvV1PlaybackFallback.rememberStereo(mediaAssetId)
                retry += 1
            } else if (next is TvPlaybackFallback.RetryWithout) {
                // The server converts what this TV cannot decode; the new session resumes at the same second.
                TvV1PlaybackFallback.remember(failedCodecFiles, appVersion, next, mediaAssetId)
                convertedOnce = true
                retry += 1
            } else {
                // A black picture plays on by itself; behind the error page nothing should. "Retry" plays on from here.
                if (restartAt == null) {
                    restartAt = player.player.currentPosition.coerceAtLeast(0L) to player.player.playWhenReady
                }
                player.player.pause()
                error = R.string.tv_playback_error_text
            }
        }

        override fun speedChosen(speed: Float) {
            chosenSpeed = speed
            val chosen = BigDecimal.valueOf(speed.toDouble()).setScale(2, RoundingMode.HALF_UP)
            // Without the preferences nobody knows what the viewer chose, so nothing is written over it.
            val known = playbackPreferences ?: return
            if (known.speed.compareTo(chosen) == 0) return
            scope.launch {
                try {
                    if (extras.saveSpeed(chosen)) playbackPreferences = playbackPreferences?.copy(speed = chosen)
                } catch (cancel: CancellationException) {
                    throw cancel
                } catch (failure: AppApiException) {
                    if (failure.statusCode == 401) onUnauthorized()
                } catch (_: Exception) {
                    // The local playback speed remains effective for this session.
                }
            }
        }

        override fun activate(action: RowAction, positionMs: Long) {
            when (action) {
                is RowAction.Audio -> selectAudioTrack(action.key)
                is RowAction.Subtitle -> selectSubtitleTrack(action.key)
                is RowAction.Tempo -> sync.choose(sync.shown.copy(tempo = action.tempo))
                RowAction.MarkPoint -> sync.mark(positionMs)
                RowAction.ApplyPoints -> sync.match(positionMs)
                RowAction.RestartPoints -> sync.restartPoints()
                RowAction.Reset -> sync.reset()
                RowAction.Remember -> {
                    sync.remember = !sync.remember
                    if (!sync.shown.isNeutral) {
                        if (sync.remember) {
                            // A new session with the same values is what makes the server keep them.
                            sync.choose(sync.shown)
                            retry += 1
                        } else {
                            scope.launch { forgetSync(api, mediaAssetId) }
                        }
                    }
                }
                is RowAction.Quality -> if (quality != action.id) {
                    quality = action.id
                    retry += 1
                }
                is RowAction.IntroMode -> savePlaybackPreferences { it.copy(introSkipModeTypeId = action.mode) }
                is RowAction.CreditsMode -> savePlaybackPreferences { it.copy(outroSkipModeTypeId = action.mode) }
                is RowAction.Autoplay -> savePlaybackPreferences { it.copy(autoplayNext = action.on) }
                RowAction.Phone -> openCompanion()
                else -> Unit
            }
        }

        override fun adjust(action: RowAction, direction: Int, repeat: Int) {
            when (action) {
                RowAction.Offset -> sync.shiftBy(direction, repeat)
                RowAction.CustomTempo -> sync.tempoBy(direction)
                else -> Unit
            }
        }
    }

    // The loading and error pages are not the player: BACK there must never leave the app.
    BackHandler(enabled = error != null || !started) {
        completePlayback(completed = false)
    }

    val seasonText = tvString(R.string.tv_player_season, NUMBER)
    val episodeText = tvString(R.string.tv_player_episode, NUMBER)

    when {
        error != null -> {
            val firstButton = remember { FocusRequester() }
            LaunchedEffect(Unit) { firstButton.requestFocus() }
            TvCenteredPanel(
                title = tvString(R.string.tv_playback_error_title),
                description = tvString(error ?: R.string.tv_playback_error_text),
            ) {
                Button(
                    onClick = { retry += 1 },
                    modifier = Modifier.focusRequester(firstButton),
                ) { Text(tvString(R.string.tv_action_retry)) }
                Button(onClick = { completePlayback(completed = false) }) { Text(tvString(R.string.tv_action_back)) }
            }
        }
        !started -> TvCenteredPanel(
            title = "Jularr TV",
            description = storageWake?.let { (attempt, maximum) ->
                tvString(R.string.tv_playback_waking, attempt.toString(), maximum.toString())
            } ?: tvString(R.string.tv_playback_preparing),
        ) {
            Text(title, style = MaterialTheme.typography.titleLarge)
            Button(onClick = { completePlayback(completed = false) }) { Text(tvString(R.string.tv_action_cancel)) }
        }
        else -> {
            val creditsStart = markers.firstOrNull { it.mediaMarkerKindTypeId == TvV1MarkerKinds.CREDITS }?.startMs
                ?.takeIf { playbackPreferences?.outroSkipModeTypeId != TvV1SkipModes.OFF }
            val season: (TvV1PlaybackAssetInfo) -> String = { asset ->
                PlayerFormat.unitLine(
                    asset,
                    season = { number -> seasonText.replace(NUMBER, number) },
                    episode = { number -> episodeText.replace(NUMBER, number) },
                )
            }
            PlayerScreen(
                player = player,
                media = PlayerMedia(
                    title = currentAsset?.canonicalTitle?.takeIf { it.isNotBlank() } ?: shownTitle,
                    line = currentAsset?.let { season(it) }.orEmpty(),
                    skipSegments = TvV1PlayerUiMapping.skipSegments(markers, playbackPreferences),
                    creditsStartMs = creditsStart,
                    chapters = chapters,
                    thumbnails = thumbnails,
                    hasPrevious = previousAsset != null,
                    hasNext = nextAsset != null,
                    nextLine = nextAsset?.let { next -> season(next).ifEmpty { tvV1PlaybackAssetTitle(next) } }.orEmpty(),
                    nextThumbnails = nextThumbnails,
                ),
                panelData = PanelData(
                    tracks = availableTracks,
                    selectedAudio = selectedAudioKey,
                    selectedSubtitle = selectedSubtitleKey,
                    sync = sync.shown,
                    remember = sync.remember,
                    firstPoint = sync.firstPoint,
                    pointProblem = sync.problem,
                    quality = quality,
                    introMode = playbackPreferences?.introSkipModeTypeId ?: TvV1SkipModes.BUTTON,
                    creditsMode = playbackPreferences?.outroSkipModeTypeId ?: TvV1SkipModes.BUTTON,
                    autoplayNext = playbackPreferences?.autoplayNext == true,
                ),
                subtitlesOn = selectedSubtitleConfig != null,
                restarting = loading || plan == null,
                speeds = SPEEDS,
                defaultSpeed = wantedSpeed,
                session = openedSession,
                host = host,
                companionVisible = companionVisible,
                onCloseCompanion = { companionVisible = false },
                companionOverlay = if (companionVisible) {{
                    TvV1CompanionOverlay(
                        url = companionInvitation?.let { issued ->
                            origin.trimEnd('/') + "/companion-pair.html#invite=" +
                                URLEncoder.encode(issued.token, Charsets.UTF_8.name())
                        },
                        expiresAt = companionInvitation?.expiresAt ?: "",
                        error = companionError?.let { tvString(it) },
                        busy = companionBusy,
                        onRenew = ::renewCompanion,
                        onDisconnect = ::disconnectCompanion,
                        onClose = { companionVisible = false },
                    )
                }} else null,
            )
        }
    }
}

private suspend fun forgetSync(api: TvPlaybackV1Client, mediaAssetId: Long) {
    try {
        api.resetAudioSync(mediaAssetId)
    } catch (cancel: CancellationException) {
        throw cancel
    } catch (_: Exception) {
        // A server without remembered sync has nothing to forget.
    }
}

private val SPEEDS = listOf(0.75f, 1f, 1.25f, 1.5f, 2f)

/** Stands for the number in the season and episode texts until the asset's is put in. */
private const val NUMBER = "\u0000"

/** Only actual server labels from the next/previous playback asset may be shown. */
internal fun tvV1PlaybackAssetTitle(asset: TvV1PlaybackAssetInfo): String =
    asset.unitTitle?.takeIf(String::isNotBlank) ?: asset.canonicalTitle
