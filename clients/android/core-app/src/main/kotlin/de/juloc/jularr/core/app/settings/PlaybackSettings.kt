package de.juloc.jularr.core.app.settings

import de.juloc.jularr.core.api.playbackextras.TvV1PlaybackExtrasClient
import de.juloc.jularr.core.api.playbackextras.TvV1PlaybackPreferences
import de.juloc.jularr.core.api.playbackextras.TvV1PlaybackPreferencesUpdate
import de.juloc.jularr.core.api.playbackextras.TvV1SkipModes
import de.juloc.jularr.core.api.playbackextras.TvV1SubtitleModes
import de.juloc.jularr.core.app.media.Answer
import de.juloc.jularr.core.app.media.ask
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import java.math.BigDecimal
import java.math.RoundingMode
import java.util.Locale

/** The languages the server takes, two letters. */
val LanguageChoices = listOf("de", "en", "ja", "es", "fr", "it", "ko")

val SkipModes = listOf(TvV1SkipModes.OFF, TvV1SkipModes.BUTTON, TvV1SkipModes.AUTOMATIC)
val SubtitleModes = listOf(
    TvV1SubtitleModes.OFF, TvV1SubtitleModes.FORCED_ONLY, TvV1SubtitleModes.WHEN_FOREIGN, TvV1SubtitleModes.ALWAYS,
)

/** The one intro and credits choice of the phone, when both are the same; null when the website set them apart. */
fun commonSkipMode(value: TvV1PlaybackPreferences): Int? =
    value.introSkipModeTypeId.takeIf { it == value.outroSkipModeTypeId }

fun speedOf(speed: Double): BigDecimal = BigDecimal.valueOf(speed).setScale(2, RoundingMode.HALF_UP)

/** "1.5×"; a whole speed keeps one decimal. */
fun speedLabel(speed: Double, locale: Locale): String {
    val text = speedOf(speed).stripTrailingZeros()
    return String.format(locale, "%." + text.scale().coerceAtLeast(1) + "f×", text.toDouble())
}

/** The profile's playback preferences on the server, with every change shown at once. */
class PlaybackSettings(private val api: TvV1PlaybackExtrasClient) {
    private val mutable = MutableStateFlow<TvV1PlaybackPreferences?>(null)
    val state: StateFlow<TvV1PlaybackPreferences?> = mutable.asStateFlow()

    suspend fun load(): Boolean = when (val answer = ask { api.preferences() }) {
        is Answer.Ok -> {
            mutable.value = answer.value
            true
        }
        is Answer.Failed -> false
    }

    /** Shows the change at once and puts the old values back when the server does not confirm it; false then. */
    suspend fun change(
        show: (TvV1PlaybackPreferences) -> TvV1PlaybackPreferences,
        save: (TvV1PlaybackPreferencesUpdate) -> TvV1PlaybackPreferencesUpdate,
    ): Boolean {
        val before = mutable.value ?: return false
        mutable.value = show(before)
        val done = ask { check(api.savePreferences(save(before.editable()))) }
        if (done is Answer.Failed) mutable.value = before
        return done is Answer.Ok
    }
}
