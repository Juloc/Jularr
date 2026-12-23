package de.juloc.jularr.phone.player

import androidx.compose.runtime.Composable
import androidx.compose.ui.unit.dp
import de.juloc.jularr.R
import de.juloc.jularr.phone.ui.Phone
import de.juloc.jularr.phone.ui.phoneString

@Composable
internal fun PanelContent(binding: PlayerBinding, panel: PlayerPanel, landscape: Boolean) {
    PanelTitle(
        phoneString(
            when (panel) {
                PlayerPanel.SETTINGS -> R.string.mobile_settings_title
                PlayerPanel.QUALITY -> R.string.mobile_player_quality
                PlayerPanel.JUMP_BACK -> R.string.mobile_player_jump_back
                PlayerPanel.JUMP_FORWARD -> R.string.mobile_player_jump_forward
                PlayerPanel.AUDIO -> R.string.mobile_player_audio
                PlayerPanel.SUBTITLES -> R.string.mobile_player_subtitles
                PlayerPanel.STYLE -> R.string.mobile_player_look_title
                PlayerPanel.SHIFT -> R.string.mobile_player_shift
                PlayerPanel.SYNC, PlayerPanel.TWO_POINT -> R.string.mobile_player_sync
                PlayerPanel.SPEED -> R.string.mobile_player_tempo
                PlayerPanel.CHAPTERS -> R.string.mobile_player_chapters
            },
        ),
    )
    when (panel) {
        PlayerPanel.SETTINGS -> SettingsPanel(binding)
        PlayerPanel.QUALITY -> QualityPanel(binding)
        PlayerPanel.JUMP_BACK -> JumpPanel(forward = false)
        PlayerPanel.JUMP_FORWARD -> JumpPanel(forward = true)
        PlayerPanel.AUDIO -> AudioPanel(binding)
        PlayerPanel.SUBTITLES -> SubtitlePanel(binding)
        PlayerPanel.STYLE -> StylePanel(binding.prefs)
        PlayerPanel.SHIFT -> ShiftPanel(binding)
        PlayerPanel.SYNC -> SyncPanel(binding)
        PlayerPanel.TWO_POINT -> TwoPointPanel(binding)
        PlayerPanel.SPEED -> SpeedPanel(binding)
        PlayerPanel.CHAPTERS ->
            ChapterStrip(binding, edge = 4.dp, textColor = Phone.colors.text) { binding.screen.open(null) }
    }
}
