package de.juloc.jularr.phone.player

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.padding
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import de.juloc.jularr.R
import de.juloc.jularr.core.app.player.TimeText
import de.juloc.jularr.phone.ui.phoneString

/** The server's quality ids; 1 is "as the device is set" and shows as the original. */
private const val ORIGINAL = 2
private const val HIGH = 3
private const val SAVER = 4

@OptIn(ExperimentalLayoutApi::class)
@Composable
internal fun SpeedPanel(binding: PlayerBinding) {
    val state = binding.state
    val locale = playerLocale()
    FlowRow(Modifier.padding(start = 6.dp, end = 6.dp, bottom = 6.dp), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
        PlayerController.SPEEDS.forEach { speed ->
            ChoiceChip(TimeText.speed(speed, locale), speed == state.speed) { binding.choices.speed(speed) }
        }
    }
    PanelDivider()
    val chosen = state.quality ?: state.appliedQuality.let { if (it == 1) ORIGINAL else it }
    PanelRow(
        phoneString(R.string.mobile_player_quality_original), { binding.choices.quality(ORIGINAL) },
        value = phoneString(R.string.mobile_player_quality_original_note), checked = chosen == ORIGINAL,
    )
    PanelRow(phoneString(R.string.mobile_player_quality_high), { binding.choices.quality(HIGH) }, checked = chosen == HIGH)
    PanelRow(
        phoneString(R.string.mobile_player_quality_saver), { binding.choices.quality(SAVER) },
        value = phoneString(R.string.mobile_player_quality_saver_note), checked = chosen == SAVER,
    )
}
