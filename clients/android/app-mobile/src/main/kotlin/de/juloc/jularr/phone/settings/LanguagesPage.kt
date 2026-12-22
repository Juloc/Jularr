package de.juloc.jularr.phone.settings

import androidx.compose.runtime.Composable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.platform.LocalContext
import de.juloc.jularr.R
import de.juloc.jularr.core.app.media.LanguageCode
import de.juloc.jularr.core.app.settings.LanguageChoices
import de.juloc.jularr.core.app.settings.SubtitleModes
import de.juloc.jularr.phone.grid.ChoiceSheet
import de.juloc.jularr.phone.player.PlayerPrefs
import de.juloc.jularr.phone.player.SubtitleColor
import de.juloc.jularr.phone.player.SubtitleSize
import de.juloc.jularr.phone.player.colorName
import de.juloc.jularr.phone.player.sizeName
import de.juloc.jularr.phone.ui.GroupLabel
import de.juloc.jularr.phone.ui.PhoneCard
import de.juloc.jularr.phone.ui.languageName
import de.juloc.jularr.phone.ui.phoneString
import de.juloc.jularr.phone.ui.textLocale

private enum class LanguageSheet { AUDIO, SUBTITLE, MODE, LOOK, COLOR }

/**
 * Sound and subtitle languages are kept on the server for the profile; size and colour of the subtitles belong to this
 * phone. A language left open follows the file (sound) or the profile (subtitles).
 */
@Composable
internal fun LanguagesPage(model: SettingsViewModel, onBack: () -> Unit) {
    val preferences by model.preferences.collectAsState()
    var sheet by rememberSaveable { mutableStateOf<LanguageSheet?>(null) }
    val context = LocalContext.current
    val prefs = remember { PlayerPrefs(context) }
    val look = sizeName(prefs.size) + ", " + colorName(prefs.color).lowercase(textLocale())
    SettingsPage(phoneString(R.string.mobile_settings_languages), onBack) {
        val value = preferences ?: return@SettingsPage LoadingCard(model)
        GroupLabel(phoneString(R.string.mobile_languages_audio))
        PhoneCard {
            LanguageRow(value.audioLanguage, phoneString(R.string.mobile_languages_original)) { sheet = LanguageSheet.AUDIO }
        }
        GroupLabel(phoneString(R.string.mobile_languages_subtitles))
        PhoneCard {
            LanguageRow(value.subtitleLanguage, phoneString(R.string.mobile_languages_profile)) { sheet = LanguageSheet.SUBTITLE }
            ValueRow(
                phoneString(R.string.mobile_languages_when), phoneString(subtitleModeName(value.subtitleModeTypeId)),
                { sheet = LanguageSheet.MODE },
            )
            ValueRow(phoneString(R.string.mobile_languages_look), look, { sheet = LanguageSheet.LOOK })
        }
    }
    val value = preferences ?: return
    val close = { sheet = null }
    when (sheet) {
        LanguageSheet.AUDIO -> LanguageSheetFor(
            phoneString(R.string.mobile_languages_original), value.audioLanguage, close,
        ) { code -> model.change({ it.copy(audioLanguage = code) }, { it.copy(audioLanguage = code) }) }
        LanguageSheet.SUBTITLE -> LanguageSheetFor(
            phoneString(R.string.mobile_languages_profile), value.subtitleLanguage, close,
        ) { code -> model.change({ it.copy(subtitleLanguage = code) }, { it.copy(subtitleLanguage = code) }) }
        LanguageSheet.MODE -> ChoiceSheet(
            phoneString(R.string.mobile_languages_when), SubtitleModes.map { phoneString(subtitleModeName(it)) },
            SubtitleModes.indexOf(value.subtitleModeTypeId),
            { index ->
                val mode = SubtitleModes[index]
                model.change({ it.copy(subtitleModeTypeId = mode) }, { it.copy(subtitleModeTypeId = mode) })
            },
            close,
        )
        // Choosing the look means both: first the size, then the colour.
        LanguageSheet.LOOK -> ChoiceSheet(
            phoneString(R.string.mobile_player_size), SubtitleSize.entries.map { sizeName(it) }, prefs.size.ordinal,
            {
                prefs.chooseSize(SubtitleSize.entries[it])
                sheet = LanguageSheet.COLOR
            },
            close,
        )
        LanguageSheet.COLOR -> ChoiceSheet(
            phoneString(R.string.mobile_player_color), SubtitleColor.entries.map { colorName(it) }, prefs.color.ordinal,
            { prefs.chooseColor(SubtitleColor.entries[it]) }, close,
        )
        null -> Unit
    }
}

@Composable
private fun LanguageRow(code: String?, unset: String, onClick: () -> Unit) {
    val two = code?.let(LanguageCode::of)
    ValueRow(
        phoneString(R.string.mobile_languages_language), two?.let { languageName(it) } ?: unset, onClick,
        leading = flagFor(two),
    )
}

@Composable
private fun LanguageSheetFor(unset: String, selected: String?, onDismiss: () -> Unit, onChoose: (String?) -> Unit) {
    val names = LanguageChoices.map { languageName(it) }
    ChoiceSheet(
        phoneString(R.string.mobile_languages_language), listOf(unset) + names,
        LanguageChoices.indexOf(selected?.let(LanguageCode::of)) + 1,
        { onChoose(LanguageChoices.getOrNull(it - 1)) }, onDismiss,
    )
}
