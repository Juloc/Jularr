package de.juloc.jularr.phone.player

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.padding
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import de.juloc.jularr.R
import de.juloc.jularr.core.app.player.AudioSyncMath
import de.juloc.jularr.phone.ui.GroupLabel
import de.juloc.jularr.phone.ui.phoneString

@Composable
internal fun sizeName(size: SubtitleSize): String = phoneString(
    when (size) {
        SubtitleSize.SMALL -> R.string.mobile_player_size_small
        SubtitleSize.MEDIUM -> R.string.mobile_player_size_medium
        SubtitleSize.LARGE -> R.string.mobile_player_size_large
    },
)

@Composable
internal fun colorName(color: SubtitleColor): String = phoneString(
    if (color == SubtitleColor.YELLOW) R.string.mobile_player_color_yellow else R.string.mobile_player_color_white,
)

@Composable
internal fun StylePanel(prefs: PlayerPrefs) {
    Group(phoneString(R.string.mobile_player_size)) {
        SubtitleSize.entries.forEach { ChoiceChip(sizeName(it), prefs.size == it) { prefs.chooseSize(it) } }
    }
    Group(phoneString(R.string.mobile_player_color)) {
        SubtitleColor.entries.forEach { ChoiceChip(colorName(it), prefs.color == it) { prefs.chooseColor(it) } }
    }
    Group(phoneString(R.string.mobile_player_background)) {
        SubtitleBack.entries.forEach {
            val name = if (it == SubtitleBack.BOX) R.string.mobile_player_background_box else R.string.mobile_player_background_shadow
            ChoiceChip(phoneString(name), prefs.back == it) { prefs.chooseBack(it) }
        }
    }
}

@Composable
private fun Group(label: String, chips: @Composable () -> Unit) {
    GroupLabel(label, Modifier.padding(start = 10.dp, top = 6.dp))
    Row(Modifier.padding(start = 8.dp, end = 8.dp, bottom = 12.dp), horizontalArrangement = Arrangement.spacedBy(8.dp)) { chips() }
}

/** Moves the subtitles earlier or later. */
@Composable
internal fun ShiftPanel(binding: PlayerBinding) {
    StepperRow(
        phoneString(R.string.mobile_player_shift), AudioSyncMath.offsetText(binding.state.subtitleShiftMs),
        phoneString(R.string.mobile_player_less), phoneString(R.string.mobile_player_more),
        binding.choices::shiftSubtitle,
    )
}
