package de.juloc.jularr.tv

import android.content.Context
import androidx.compose.ui.graphics.Color
import de.juloc.jularr.core.design.PlayerDesignConfigLoader
import de.juloc.jularr.core.design.PlayerSeekSteps

data class TvPlayerDesign(
    val overlay: Color,
    val sheet: Color,
    val subtitleText: Color,
    val subtitleBackground: Color,
    val accent: Color,
    val muted: Color,
    val focus: Color,
    val controlRadiusDp: Int,
    val sheetRadiusDp: Int,
    val spacingSmallDp: Int,
    val spacingMediumDp: Int,
    val spacingLargeDp: Int,
    val controlSizeDp: Int,
    val subtitlePreferredSp: Int,
    val controlsAutoHideMs: Long,
    val seek: PlayerSeekSteps,
    val playbackSpeeds: List<Double> = listOf(1.0),
)

object TvPlayerDesignLoader {
    // The tokens are a read-only asset: parse them once per process, not once per card on the main thread.
    @Volatile
    private var cached: TvPlayerDesign? = null

    /** The built-in tokens, with the server's accent (TvLook) in place of the built-in one when it sent one. */
    fun load(context: Context): TvPlayerDesign {
        val design = cached ?: parse(context.applicationContext ?: context).also { cached = it }
        return TvLook.accent?.let { design.copy(accent = Color(it)) } ?: design
    }

    private fun parse(context: Context): TvPlayerDesign {
        val config = PlayerDesignConfigLoader.load(context)
        return TvPlayerDesign(
            overlay = Color(config.overlayColor),
            sheet = Color(config.sheetColor),
            subtitleText = Color(config.subtitleTextColor),
            subtitleBackground = Color(config.subtitleBackgroundColor),
            accent = Color(config.accentColor),
            muted = Color(config.mutedColor),
            focus = Color(config.focusColor),
            controlRadiusDp = config.controlRadiusDp,
            sheetRadiusDp = config.sheetRadiusDp,
            spacingSmallDp = config.spacingSmallDp,
            spacingMediumDp = config.spacingMediumDp,
            spacingLargeDp = config.spacingLargeDp,
            controlSizeDp = config.tvControlSizeDp,
            subtitlePreferredSp = config.subtitlePreferredSp,
            controlsAutoHideMs = config.controlsAutoHideMs,
            seek = config.seek,
            playbackSpeeds = config.playbackSpeeds,
        )
    }
}
