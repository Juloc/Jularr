package de.juloc.jularr.phone.settings

import androidx.compose.runtime.Composable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.platform.LocalContext
import de.juloc.jularr.R
import de.juloc.jularr.phone.ui.GroupLabel
import de.juloc.jularr.phone.ui.PhoneSettings
import de.juloc.jularr.core.app.player.JumpSeconds
import de.juloc.jularr.core.app.settings.SkipModes
import de.juloc.jularr.core.app.settings.commonSkipMode
import de.juloc.jularr.core.app.settings.speedLabel
import de.juloc.jularr.core.app.settings.speedOf
import de.juloc.jularr.phone.grid.ChoiceSheet
import de.juloc.jularr.phone.ui.PhoneCard
import de.juloc.jularr.phone.ui.phoneString
import de.juloc.jularr.phone.ui.textLocale

/** The defaults of this phone: original, high and data saver. */
private const val ORIGINAL = 2
private val DefaultQualities = listOf(ORIGINAL, 3, 4)

private enum class PlaybackSheet { SKIP, SPEED, QUALITY, JUMP_BACK, JUMP_FORWARD, QUALITY_WIFI, QUALITY_MOBILE }

@Composable
internal fun PlaybackPage(model: SettingsViewModel, onBack: () -> Unit) {
    val preferences by model.preferences.collectAsState()
    val sessions by model.sessions.collectAsState()
    var sheet by rememberSaveable { mutableStateOf<PlaybackSheet?>(null) }
    val locale = textLocale()
    val context = LocalContext.current
    val quality = sessions?.firstOrNull { it.isCurrent }?.playbackQuality
    SettingsPage(phoneString(R.string.mobile_settings_playback), onBack) {
        val value = preferences
        if (value == null) LoadingCard(model) else PhoneCard {
            SwitchRow(phoneString(R.string.mobile_playback_autoplay), value.autoplayNext) { on ->
                model.change({ it.copy(autoplayNext = on) }, { it.copy(autoplayNext = on) })
            }
            val skip = commonSkipMode(value)
            ValueRow(phoneString(R.string.mobile_playback_skip), skip?.let { phoneString(skipName(it)) }, { sheet = PlaybackSheet.SKIP })
            ValueRow(phoneString(R.string.mobile_playback_speed), speedLabel(value.speed.toDouble(), locale), { sheet = PlaybackSheet.SPEED })
            if (quality != null) {
                ValueRow(phoneString(R.string.mobile_playback_quality), phoneString(qualityName(quality)), { sheet = PlaybackSheet.QUALITY })
            }
        }
        PlayerGroup { sheet = it }
    }
    val close = { sheet = null }
    if (sheet == PlaybackSheet.JUMP_BACK || sheet == PlaybackSheet.JUMP_FORWARD) {
        val forward = sheet == PlaybackSheet.JUMP_FORWARD
        val jump = PhoneSettings.jump
        return ChoiceSheet(
            phoneString(if (forward) R.string.mobile_player_jump_forward else R.string.mobile_player_jump_back),
            JumpSeconds.CHOICES.map { phoneString(R.string.mobile_player_seconds, it) },
            JumpSeconds.CHOICES.indexOf(if (forward) jump.forward else jump.back),
            {
                val seconds = JumpSeconds.CHOICES[it]
                PhoneSettings.chooseJump(context, if (forward) jump.copy(forward = seconds) else jump.copy(back = seconds))
            },
            close,
        )
    }
    if (sheet == PlaybackSheet.QUALITY_WIFI || sheet == PlaybackSheet.QUALITY_MOBILE) {
        val wifi = sheet == PlaybackSheet.QUALITY_WIFI
        val chosen = (if (wifi) PhoneSettings.wifiQuality else PhoneSettings.mobileQuality) ?: ORIGINAL
        return ChoiceSheet(
            phoneString(if (wifi) R.string.mobile_playback_quality_wifi else R.string.mobile_playback_quality_mobile),
            DefaultQualities.map { phoneString(qualityName(it)) }, DefaultQualities.indexOf(chosen),
            {
                if (wifi) PhoneSettings.chooseWifiQuality(context, DefaultQualities[it])
                else PhoneSettings.chooseMobileQuality(context, DefaultQualities[it])
            },
            close,
        )
    }
    val value = preferences ?: return
    when (sheet) {
        PlaybackSheet.SKIP -> ChoiceSheet(
            phoneString(R.string.mobile_playback_skip), SkipModes.map { phoneString(skipName(it)) },
            SkipModes.indexOf(commonSkipMode(value)),
            { index ->
                val mode = SkipModes[index]
                model.change(
                    { it.copy(introSkipModeTypeId = mode, outroSkipModeTypeId = mode) },
                    { it.copy(introSkipModeTypeId = mode, outroSkipModeTypeId = mode) },
                )
            },
            close,
        )
        PlaybackSheet.SPEED -> ChoiceSheet(
            phoneString(R.string.mobile_playback_speed), Speeds.map { speedLabel(it, locale) },
            Speeds.indexOfFirst { speedOf(it).compareTo(value.speed) == 0 },
            { index ->
                val speed = speedOf(Speeds[index])
                model.change({ it.copy(speed = speed) }, { it.copy(speed = speed) })
            },
            close,
        )
        PlaybackSheet.QUALITY -> ChoiceSheet(
            phoneString(R.string.mobile_playback_quality), Qualities.map { phoneString(qualityName(it)) },
            Qualities.indexOf(quality), { model.setQuality(Qualities[it]) }, close,
        )
        PlaybackSheet.JUMP_BACK, PlaybackSheet.JUMP_FORWARD,
        PlaybackSheet.QUALITY_WIFI, PlaybackSheet.QUALITY_MOBILE, null -> Unit
    }
}

/** What this phone's player does with touches and when the app is left. */
@Composable
private fun PlayerGroup(onSheet: (PlaybackSheet) -> Unit) {
    val context = LocalContext.current
    GroupLabel(phoneString(R.string.mobile_playback_player))
    PhoneCard {
        ValueRow(
            phoneString(R.string.mobile_playback_quality_wifi),
            phoneString(qualityName(PhoneSettings.wifiQuality ?: ORIGINAL)), { onSheet(PlaybackSheet.QUALITY_WIFI) },
        )
        ValueRow(
            phoneString(R.string.mobile_playback_quality_mobile),
            phoneString(qualityName(PhoneSettings.mobileQuality ?: ORIGINAL)), { onSheet(PlaybackSheet.QUALITY_MOBILE) },
        )
        ValueRow(
            phoneString(R.string.mobile_player_jump_back),
            phoneString(R.string.mobile_player_seconds, PhoneSettings.jump.back), { onSheet(PlaybackSheet.JUMP_BACK) },
        )
        ValueRow(
            phoneString(R.string.mobile_player_jump_forward),
            phoneString(R.string.mobile_player_seconds, PhoneSettings.jump.forward), { onSheet(PlaybackSheet.JUMP_FORWARD) },
        )
        SwitchRow(phoneString(R.string.mobile_playback_swipe), PhoneSettings.swipeLevels) {
            PhoneSettings.chooseSwipeLevels(context, it)
        }
        SwitchRow(phoneString(R.string.mobile_playback_pip), PhoneSettings.pipOnLeave) {
            PhoneSettings.choosePipOnLeave(context, it)
        }
    }
}
