package de.juloc.jularr.phone.settings

import de.juloc.jularr.core.api.playbackextras.TvV1PlaybackExtrasClient
import de.juloc.jularr.core.api.playbackextras.TvV1PlaybackPreferences
import de.juloc.jularr.core.api.playbackextras.TvV1PlaybackPreferencesUpdate
import de.juloc.jularr.core.api.profile.TvAccountSessionV1
import de.juloc.jularr.core.api.profile.TvV1ProfileClient
import de.juloc.jularr.core.app.media.Answer
import de.juloc.jularr.core.app.media.ask
import de.juloc.jularr.core.app.settings.PlaybackSettings
import de.juloc.jularr.core.app.settings.sortedSessions
import de.juloc.jularr.phone.session.TitleActions
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.launch

/**
 * The profile's playback preferences and the devices signed in, shared by the settings pages of the account. The picture
 * quality is kept by the server for this device's session.
 */
internal class SettingsViewModel(
    extras: TvV1PlaybackExtrasClient,
    private val profile: TvV1ProfileClient,
    private val titles: TitleActions,
) {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    private val playback = PlaybackSettings(extras)
    val preferences: StateFlow<TvV1PlaybackPreferences?> = playback.state

    private val mutableSessions = MutableStateFlow<List<TvAccountSessionV1>?>(null)
    val sessions: StateFlow<List<TvAccountSessionV1>?> = mutableSessions.asStateFlow()

    private val mutableFailed = MutableStateFlow(false)
    /** The server did not answer and there is nothing to show. */
    val failed: StateFlow<Boolean> = mutableFailed.asStateFlow()

    /** Called when a settings page comes up: the server may have been changed elsewhere. */
    fun load() {
        mutableFailed.value = false
        scope.launch {
            if (!playback.load() && preferences.value == null) mutableFailed.value = true
        }
        loadSessions()
    }

    fun change(
        show: (TvV1PlaybackPreferences) -> TvV1PlaybackPreferences,
        save: (TvV1PlaybackPreferencesUpdate) -> TvV1PlaybackPreferencesUpdate,
    ) {
        scope.launch { if (!playback.change(show, save)) titles.fail() }
    }

    fun setQuality(quality: Int) {
        val current = mutableSessions.value?.firstOrNull { it.isCurrent } ?: return
        val before = mutableSessions.value
        mutableSessions.value = before?.map { if (it.isCurrent) it.copy(playbackQuality = quality) else it }
        scope.launch {
            if (ask { profile.setPlaybackQuality(current.id, quality) } is Answer.Failed) {
                mutableSessions.value = before
                titles.fail()
            }
        }
    }

    /** Signs another device out; [onSelf] runs if the server says it was this one. */
    fun revoke(session: TvAccountSessionV1, onSelf: () -> Unit) {
        scope.launch {
            when (val answer = ask { profile.revokeSession(session.id) }) {
                is Answer.Failed -> titles.fail()
                is Answer.Ok -> if (answer.value) onSelf() else loadSessions()
            }
        }
    }

    fun close() = scope.cancel()

    private fun loadSessions() {
        scope.launch {
            val answer = ask { sortedSessions(profile.sessions()) }
            if (answer is Answer.Ok) mutableSessions.value = answer.value
            else if (mutableSessions.value == null) mutableFailed.value = true
        }
    }
}
