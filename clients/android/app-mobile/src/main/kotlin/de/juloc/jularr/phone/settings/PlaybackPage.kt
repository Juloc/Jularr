package de.juloc.jularr.phone.settings

import androidx.compose.runtime.Composable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import de.juloc.jularr.R
import de.juloc.jularr.core.app.settings.SkipModes
import de.juloc.jularr.core.app.settings.commonSkipMode
import de.juloc.jularr.core.app.settings.speedLabel
import de.juloc.jularr.core.app.settings.speedOf
import de.juloc.jularr.phone.grid.ChoiceSheet
import de.juloc.jularr.phone.ui.PhoneCard
import de.juloc.jularr.phone.ui.phoneString
import de.juloc.jularr.phone.ui.textLocale

private enum class PlaybackSheet { SKIP, SPEED, QUALITY }

@Composable
internal fun PlaybackPage(model: SettingsViewModel, onBack: () -> Unit) {
    val preferences by model.preferences.collectAsState()
    val sessions by model.sessions.collectAsState()
    var sheet by rememberSaveable { mutableStateOf<PlaybackSheet?>(null) }
    val locale = textLocale()
    val quality = sessions?.firstOrNull { it.isCurrent }?.playbackQuality
    SettingsPage(phoneString(R.string.mobile_settings_playback), onBack) {
        val value = preferences ?: return@SettingsPage LoadingCard(model)
        PhoneCard {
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
    }
    val value = preferences ?: return
    val close = { sheet = null }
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
        null -> Unit
    }
}
