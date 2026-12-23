package de.juloc.jularr.phone.player

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.padding
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import de.juloc.jularr.core.app.player.TimeText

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
}
