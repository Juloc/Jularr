package de.juloc.jularr.phone.player

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import de.juloc.jularr.R
import de.juloc.jularr.core.app.player.AudioSyncMath
import de.juloc.jularr.core.app.player.TimeText
import de.juloc.jularr.core.app.player.TwoPointResult
import de.juloc.jularr.phone.ui.Phone
import de.juloc.jularr.phone.ui.PhoneSwitch
import de.juloc.jularr.phone.ui.phoneString

@Composable
private fun OffsetRow(binding: PlayerBinding) = StepperRow(
    phoneString(R.string.mobile_player_shift), AudioSyncMath.offsetText(binding.state.sync.shown.offsetMs),
    phoneString(R.string.mobile_player_less), phoneString(R.string.mobile_player_more),
    binding.choices::shiftSound,
)

@Composable
internal fun SyncPanel(binding: PlayerBinding) {
    val sync = binding.state.sync
    OffsetRow(binding)
    StepperRow(
        phoneString(R.string.mobile_player_tempo), AudioSyncMath.tempoText(sync.shown.tempo, playerLocale()),
        phoneString(R.string.mobile_player_less), phoneString(R.string.mobile_player_more),
        binding.choices::tempo,
    )
    PanelRow(phoneString(R.string.mobile_player_two_points), { binding.screen.open(PlayerPanel.TWO_POINT) }, icon = PlayerIcons.Sync, opens = true)
    PanelDivider()
    Row(
        Modifier.fillMaxWidth().heightIn(min = 50.dp).padding(horizontal = 16.dp),
        horizontalArrangement = Arrangement.spacedBy(12.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Text(phoneString(R.string.mobile_player_remember), fontSize = 15.sp, modifier = Modifier.weight(1f))
        PhoneSwitch(sync.remember, binding.choices::rememberSync)
    }
    PanelRow(phoneString(R.string.mobile_player_reset), binding.choices::resetSync, icon = PlayerIcons.Reset)
}

/** Fit the sound here, mark it, fit it again further on; both places together give offset and tempo. */
@Composable
internal fun TwoPointPanel(binding: PlayerBinding) {
    val sync = binding.state.sync
    val first = sync.firstPoint
    val hint = when {
        first == null -> R.string.mobile_player_two_step1
        sync.problem == TwoPointResult.TooClose -> R.string.mobile_player_two_too_close
        sync.problem == TwoPointResult.DoesNotFit -> R.string.mobile_player_two_no_fit
        else -> R.string.mobile_player_two_step2
    }
    Text(
        phoneString(hint), color = Phone.colors.muted, fontSize = 13.5.sp, lineHeight = 19.sp,
        modifier = Modifier.padding(start = 14.dp, end = 14.dp, bottom = 8.dp),
    )
    OffsetRow(binding)
    if (first == null) {
        PanelRow(phoneString(R.string.mobile_player_two_mark), binding.choices::markSync)
    } else {
        PanelRow(phoneString(R.string.mobile_player_two_apply), binding.choices::applySync, value = TimeText.time(first.videoMs))
        PanelRow(phoneString(R.string.mobile_player_two_restart), binding.choices::restartSync, icon = PlayerIcons.Reset)
    }
}
