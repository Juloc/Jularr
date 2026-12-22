package de.juloc.jularr.tv

import android.content.Context
import androidx.compose.ui.graphics.Color
import de.juloc.jularr.core.design.PlayerDesignConfigLoader
import de.juloc.jularr.core.design.PlayerSeekSteps

data class TvPlayerDesign(
    val muted: Color,
    val controlsAutoHideMs: Long,
    val seek: PlayerSeekSteps,
    val playbackSpeeds: List<Double> = listOf(1.0),
)

object TvPlayerDesignLoader {
    // The tokens are a read-only asset: parse them once per process, not once per card on the main thread.
    @Volatile
    private var cached: TvPlayerDesign? = null

    fun load(context: Context): TvPlayerDesign =
        cached ?: parse(context.applicationContext ?: context).also { cached = it }

    private fun parse(context: Context): TvPlayerDesign {
        val config = PlayerDesignConfigLoader.load(context)
        return TvPlayerDesign(
            muted = Color(config.mutedColor),
            controlsAutoHideMs = config.controlsAutoHideMs,
            seek = config.seek,
            playbackSpeeds = config.playbackSpeeds,
        )
    }
}
