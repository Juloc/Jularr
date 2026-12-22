package de.juloc.jularr.tv.settings

import androidx.activity.compose.BackHandler
import androidx.compose.foundation.background
import androidx.compose.foundation.focusGroup
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.runtime.withFrameNanos
import androidx.compose.ui.ExperimentalComposeUiApi
import androidx.compose.ui.Modifier
import androidx.compose.ui.focus.FocusDirection
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusProperties
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.focus.focusRestorer
import androidx.compose.ui.focus.onFocusChanged
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Rect
import androidx.compose.ui.layout.boundsInRoot
import androidx.compose.ui.layout.onGloballyPositioned
import androidx.compose.ui.layout.positionInRoot
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.text.font.FontWeight
import androidx.tv.material3.MaterialTheme
import androidx.tv.material3.Text
import de.juloc.jularr.core.api.AppApiException
import de.juloc.jularr.core.api.playbackextras.TvV1PlaybackExtrasClient
import de.juloc.jularr.core.api.playbackextras.TvV1PlaybackPreferences
import de.juloc.jularr.core.api.playbackextras.TvV1PlaybackPreferencesUpdate
import de.juloc.jularr.core.api.playbackextras.TvV1SkipModes
import de.juloc.jularr.core.api.playbackextras.TvV1SubtitleModes
import de.juloc.jularr.core.api.profile.TvAccountSessionV1
import de.juloc.jularr.core.api.profile.TvV1ProfileClient
import de.juloc.jularr.tv.R
import de.juloc.jularr.tv.TvFocusMemory
import de.juloc.jularr.tv.TvPlayerDesignLoader
import de.juloc.jularr.tv.TvTexts
import de.juloc.jularr.tv.search.SearchChoice
import de.juloc.jularr.tv.search.SearchDimens
import de.juloc.jularr.tv.search.SearchPillMenu
import de.juloc.jularr.tv.tvString
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.launch

/** The focus memory keys: the open section, and the account line a sub page was opened from. */
private const val MEMORY_SECTION = "settings"
private const val MEMORY_ROW = "settings_row"

private enum class Choose { SKIP, SPEED, QUALITY, AUDIO, SUBTITLE_MODE, SUBTITLE_LANGUAGE }

private enum class Ask { SIGN_OUT, SERVER }

/**
 * Settings: the sections on the left, the open section on the right. Focusing a section opens it; right or OK moves into it and BACK
 * comes out again. Only what the server or the app stores is shown.
 */
@OptIn(ExperimentalComposeUiApi::class)
@Composable
internal fun TvSettingsScreen(
    serverOrigin: String,
    error: String?,
    accountName: String?,
    accountCount: Int,
    focusMemory: TvFocusMemory,
    playbackExtras: TvV1PlaybackExtrasClient,
    profileApi: TvV1ProfileClient,
    canReadSessions: Boolean,
    canManageSessions: Boolean,
    onUnauthorized: () -> Unit,
    onSwitchAccount: () -> Unit,
    onOpenStatistics: (() -> Unit)?,
    onOpenSessions: (() -> Unit)?,
    onSignOut: () -> Unit,
    onChangeServer: () -> Unit,
    /** Opened from the update hint of the home screen: show the updates and look at once. */
    checkOnOpen: Boolean,
) {
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    val returningRow = remember { AccountRow.entries.firstOrNull { it.name == focusMemory.recall(MEMORY_ROW) } }
    var section by remember {
        mutableStateOf(if (checkOnOpen) SettingsSection.UPDATES else sectionOf(focusMemory.recall(MEMORY_SECTION)))
    }
    val updates = rememberTvUpdates(checkOnOpen)
    var preferences by remember(playbackExtras) { mutableStateOf<TvV1PlaybackPreferences?>(null) }
    var problem by remember { mutableStateOf<String?>(null) }
    var sessions by remember(profileApi) { mutableStateOf<List<TvAccountSessionV1>?>(null) }
    var saving by remember { mutableStateOf(false) }
    var choosing by remember { mutableStateOf<Choose?>(null) }
    var confirmation by remember { mutableStateOf(Confirmation<Ask>()) }
    var licences by remember { mutableStateOf(false) }
    var inContent by remember { mutableStateOf(false) }
    var origin by remember { mutableStateOf(Offset.Zero) }
    val sectionFocus = remember { SettingsSection.entries.associateWith { FocusRequester() } }
    val accountFocus = remember { AccountRow.entries.associateWith { FocusRequester() } }
    val chooseFocus = remember { Choose.entries.associateWith { FocusRequester() } }
    val bounds = remember { mutableMapOf<Choose, Rect>() }
    val content = remember { FocusRequester() }
    val serverFailed = tvString(R.string.tv_settings_unreachable)
    val saveFailed = tvString(R.string.tv_settings_save_failed)

    suspend fun call(message: String, block: suspend () -> Unit) {
        try {
            block()
            problem = null
        } catch (cancel: CancellationException) {
            throw cancel
        } catch (failure: AppApiException) {
            if (failure.statusCode == 401) onUnauthorized() else problem = "$message (${failure.code})"
        } catch (_: Exception) {
            problem = message
        }
    }
    LaunchedEffect(playbackExtras) { call(serverFailed) { preferences = playbackExtras.preferences() } }
    LaunchedEffect(profileApi) { if (canReadSessions) call(serverFailed) { sessions = profileApi.sessions() } }

    fun save(update: TvV1PlaybackPreferencesUpdate) {
        if (saving) return
        saving = true
        scope.launch {
            call(saveFailed) {
                check(playbackExtras.savePreferences(update))
                // The server is authoritative: read back what it kept.
                preferences = playbackExtras.preferences()
            }
            saving = false
        }
    }

    fun saveQuality(quality: Int) {
        val current = sessions?.firstOrNull { it.isCurrent } ?: return
        if (saving) return
        saving = true
        scope.launch {
            call(saveFailed) {
                profileApi.setPlaybackQuality(current.id, quality)
                sessions = profileApi.sessions()
            }
            saving = false
        }
    }

    fun refocus(requester: FocusRequester) {
        scope.launch {
            withFrameNanos { }
            runCatching { requester.requestFocus() }
        }
    }

    fun closeMenu() {
        val kind = choosing ?: return
        choosing = null
        refocus(chooseFocus.getValue(kind))
    }

    LaunchedEffect(Unit) {
        withFrameNanos { }
        focusMemory.forget(MEMORY_ROW)
        runCatching { (returningRow?.let(accountFocus::getValue) ?: sectionFocus.getValue(section)).requestFocus() }
    }
    BackHandler(enabled = inContent) { runCatching { sectionFocus.getValue(section).requestFocus() } }

    fun chooseModifier(kind: Choose) = Modifier.focusRequester(chooseFocus.getValue(kind)).onGloballyPositioned { bounds[kind] = it.boundsInRoot() }

    val scheme = MaterialTheme.colorScheme
    Box(Modifier.fillMaxSize().background(scheme.background).onGloballyPositioned { origin = it.positionInRoot() }) {
        Row(Modifier.fillMaxSize().padding(start = SearchDimens.Start)) {
            Column(Modifier.width(SettingsDimens.ListWidth)) {
                Text(
                    tvString(R.string.tv_sidebar_settings),
                    color = scheme.onSurface,
                    fontSize = SettingsDimens.TitleSize,
                    fontWeight = FontWeight.SemiBold,
                    modifier = Modifier.padding(start = SettingsDimens.TitleInset, top = SettingsDimens.TitleTop, bottom = SettingsDimens.ListTop),
                )
                Column(
                    Modifier.focusProperties { enter = { sectionFocus.getValue(section) } }.focusGroup(),
                    verticalArrangement = Arrangement.spacedBy(SettingsDimens.RowGap),
                ) {
                    SettingsSection.entries.forEach { entry ->
                        SettingsRow(
                            tvString(entry.label),
                            onClick = { runCatching { content.requestFocus() } },
                            modifier = Modifier.focusRequester(sectionFocus.getValue(entry)).focusProperties { right = content },
                            marked = entry == section && inContent,
                            onFocused = {
                                section = entry
                                focusMemory.remember(MEMORY_SECTION, entry.name)
                            },
                        )
                    }
                }
            }
            Spacer(Modifier.width(SettingsDimens.Gap))
            Column(
                Modifier
                    .width(SettingsDimens.DetailWidth)
                    .verticalScroll(rememberScrollState())
                    .padding(top = SettingsDimens.DetailTop, bottom = SettingsDimens.GroupGap)
                    .onFocusChanged { inContent = it.hasFocus }
                    .focusRequester(content)
                    .focusProperties { exit = { if (it == FocusDirection.Left) sectionFocus.getValue(section) else FocusRequester.Default } }
                    .focusRestorer()
                    .focusGroup(),
                verticalArrangement = Arrangement.spacedBy(SettingsDimens.RowGap),
            ) {
                (problem ?: error)?.let { Text(it, color = scheme.error, fontSize = SettingsDimens.Body) }
                val value = preferences
                when (section) {
                    SettingsSection.APPEARANCE -> AppearanceSection()
                    SettingsSection.PLAYBACK -> if (value != null) {
                        SettingsRow(
                            tvString(R.string.tv_settings_autoplay_next),
                            { save(PreferenceChange.autoplayNext(value, !value.autoplayNext)) },
                            checked = value.autoplayNext,
                        )
                        SettingsRow(
                            tvString(R.string.tv_settings_skip),
                            { choosing = Choose.SKIP },
                            chooseModifier(Choose.SKIP),
                            value = skipLabel(commonSkipMode(value)),
                        )
                        SettingsRow(
                            tvString(R.string.tv_settings_playback_speed),
                            { choosing = Choose.SPEED },
                            chooseModifier(Choose.SPEED),
                            value = speedLabel(value.speed.toDouble(), TvTexts.locale),
                        )
                        val quality = sessions?.firstOrNull { it.isCurrent }?.playbackQuality
                        if (canManageSessions && quality != null) {
                            SettingsRow(
                                tvString(R.string.tv_settings_quality),
                                { choosing = Choose.QUALITY },
                                chooseModifier(Choose.QUALITY),
                                value = qualityLabel(quality),
                            )
                        }
                    }
                    SettingsSection.LANGUAGES -> if (value != null) {
                        Caption(tvString(R.string.tv_settings_audio_group))
                        SettingsRow(
                            tvString(R.string.tv_settings_language),
                            { choosing = Choose.AUDIO },
                            chooseModifier(Choose.AUDIO),
                            value = value.audioLanguage?.let { languageName(it, value.profileLanguage) }
                                ?: tvString(R.string.tv_settings_original_audio),
                        )
                        Spacer(Modifier.height(SettingsDimens.GroupGap / 2))
                        Caption(tvString(R.string.tv_settings_subtitle_group))
                        SettingsRow(
                            tvString(R.string.tv_settings_subtitle_when),
                            { choosing = Choose.SUBTITLE_MODE },
                            chooseModifier(Choose.SUBTITLE_MODE),
                            value = subtitleModeLabel(value.subtitleModeTypeId),
                        )
                        SettingsRow(
                            tvString(R.string.tv_settings_language),
                            { choosing = Choose.SUBTITLE_LANGUAGE },
                            chooseModifier(Choose.SUBTITLE_LANGUAGE),
                            value = languageName(value.subtitleLanguage ?: value.profileLanguage, value.profileLanguage),
                        )
                    }
                    SettingsSection.ACCOUNT -> AccountSection(
                        name = accountName,
                        serverOrigin = serverOrigin,
                        accountCount = accountCount,
                        sessionCount = sessions?.size,
                        onSwitchAccount = {
                            focusMemory.remember(MEMORY_ROW, AccountRow.SWITCH.name)
                            onSwitchAccount()
                        },
                        onOpenSessions = onOpenSessions?.let { open ->
                            {
                                focusMemory.remember(MEMORY_ROW, AccountRow.SESSIONS.name)
                                open()
                            }
                        },
                        onOpenStatistics = onOpenStatistics?.let { open ->
                            {
                                focusMemory.remember(MEMORY_ROW, AccountRow.STATISTICS.name)
                                open()
                            }
                        },
                        onSignOut = { confirmation = confirmation.ask(Ask.SIGN_OUT) },
                        rowModifier = { Modifier.focusRequester(accountFocus.getValue(it)) },
                    )
                    SettingsSection.UPDATES -> UpdatesSection(
                        updates,
                        lastChecked = checkedText(checkAge(updates.lastCheckedAtMillis, System.currentTimeMillis())),
                        serverOrigin = serverOrigin,
                        onServer = { confirmation = confirmation.ask(Ask.SERVER) },
                        onLicences = { licences = true },
                        actionModifier = Modifier,
                    )
                    SettingsSection.PHONE -> PhoneSection()
                }
            }
        }

        val kind = choosing
        val value = preferences
        if (kind != null && value != null) {
            val width = with(LocalDensity.current) { SearchDimens.MenuWidth.toPx() }
            val row = bounds[kind]?.translate(-origin)
            if (row != null) {
                fun choice(key: String, label: String, current: Boolean, pick: () -> Unit) =
                    SearchChoice(key, label, current, onPick = { closeMenu(); pick() })
                val speeds = remember { TvPlayerDesignLoader.load(context).playbackSpeeds }
                val choices = when (kind) {
                    Choose.SKIP -> SkipModes.map { mode ->
                        choice("$mode", skipLabel(mode), commonSkipMode(value) == mode) { save(PreferenceChange.skip(value, mode)) }
                    }
                    Choose.SPEED -> speeds.map { speed ->
                        choice("$speed", speedLabel(speed, TvTexts.locale), value.speed.toDouble() == speed) {
                            save(PreferenceChange.speed(value, speed))
                        }
                    }
                    Choose.QUALITY -> Qualities.map { quality ->
                        choice("$quality", qualityLabel(quality), sessions?.firstOrNull { it.isCurrent }?.playbackQuality == quality) {
                            saveQuality(quality)
                        }
                    }
                    Choose.AUDIO -> buildList {
                        add(choice("any", tvString(R.string.tv_settings_original_audio), value.audioLanguage == null) {
                            save(PreferenceChange.audio(value, null))
                        })
                        TvLanguageCodes.forEach { code ->
                            add(choice(code, languageName(code, value.profileLanguage), value.audioLanguage == code) {
                                save(PreferenceChange.audio(value, code))
                            })
                        }
                    }
                    Choose.SUBTITLE_MODE -> SubtitleModes.map { mode ->
                        choice("$mode", subtitleModeLabel(mode), value.subtitleModeTypeId == mode) {
                            save(PreferenceChange.subtitleMode(value, mode))
                        }
                    }
                    Choose.SUBTITLE_LANGUAGE -> TvLanguageCodes.map { code ->
                        choice(code, languageName(code, value.profileLanguage), (value.subtitleLanguage ?: value.profileLanguage) == code) {
                            save(PreferenceChange.subtitleLanguage(value, code))
                        }
                    }
                }
                SearchPillMenu(Rect(row.right - width, row.top, row.right, row.bottom), choices, ::closeMenu)
            }
        }

        confirmation.pending?.let { ask ->
            fun back() = refocus(if (ask == Ask.SIGN_OUT) accountFocus.getValue(AccountRow.SIGN_OUT) else content)
            ConfirmBox(
                title = tvString(if (ask == Ask.SIGN_OUT) R.string.tv_settings_sign_out_question else R.string.tv_settings_server_question),
                confirmLabel = tvString(if (ask == Ask.SIGN_OUT) R.string.tv_profile_sign_out else R.string.tv_profile_change_server),
                onConfirm = {
                    val (next, target) = confirmation.confirm()
                    confirmation = next
                    when (target) {
                        Ask.SIGN_OUT -> onSignOut()
                        Ask.SERVER -> onChangeServer()
                        null -> Unit
                    }
                },
                onCancel = {
                    confirmation = confirmation.cancel()
                    back()
                },
            )
        }
        if (licences) {
            LicencesScreen {
                licences = false
                refocus(content)
            }
        }
    }
}

@Composable
private fun Caption(text: String) {
    Text(
        text,
        color = MaterialTheme.colorScheme.onSurfaceVariant,
        fontSize = SettingsDimens.Caption,
        modifier = Modifier.padding(start = SettingsDimens.RowPadding),
    )
}

private val SettingsSection.label: Int
    get() = when (this) {
        SettingsSection.APPEARANCE -> R.string.tv_settings_appearance
        SettingsSection.PLAYBACK -> R.string.tv_settings_playback
        SettingsSection.LANGUAGES -> R.string.tv_settings_languages
        SettingsSection.ACCOUNT -> R.string.tv_settings_account
        SettingsSection.UPDATES -> R.string.tv_settings_updates
        SettingsSection.PHONE -> R.string.tv_settings_phone
    }

/** Null: intro and credits were set differently on the web. */
@Composable
private fun skipLabel(mode: Int?): String = tvString(
    when (mode) {
        TvV1SkipModes.OFF -> R.string.tv_settings_off
        TvV1SkipModes.BUTTON -> R.string.tv_settings_skip_button
        TvV1SkipModes.AUTOMATIC -> R.string.tv_settings_skip_automatic
        else -> R.string.tv_settings_skip_mixed
    },
)

@Composable
private fun subtitleModeLabel(mode: Int): String = tvString(
    when (mode) {
        TvV1SubtitleModes.OFF -> R.string.tv_settings_off
        TvV1SubtitleModes.FORCED_ONLY -> R.string.tv_settings_subtitle_forced
        TvV1SubtitleModes.WHEN_FOREIGN -> R.string.tv_settings_subtitle_foreign
        else -> R.string.tv_settings_subtitle_always
    },
)

@Composable
private fun qualityLabel(quality: Int): String = tvString(
    when (quality) {
        2 -> R.string.tv_settings_quality_original
        3 -> R.string.tv_settings_quality_high
        4 -> R.string.tv_settings_quality_saver
        else -> R.string.tv_settings_quality_automatic
    },
)

@Composable
private fun checkedText(age: CheckAge): String? = when (age) {
    CheckAge.Never -> null
    CheckAge.JustNow -> tvString(R.string.tv_settings_checked_now)
    is CheckAge.Minutes -> tvString(R.string.tv_settings_checked_minutes, age.count)
    is CheckAge.Hours -> tvString(R.string.tv_settings_checked_hours, age.count)
    is CheckAge.Days -> tvString(R.string.tv_settings_checked_days, age.count)
}
