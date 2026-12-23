package de.juloc.jularr.tv.player

import androidx.annotation.StringRes
import de.juloc.jularr.core.api.playbackextras.TvV1PlaybackTrack
import de.juloc.jularr.core.api.playbackextras.TvV1SkipModes
import de.juloc.jularr.tv.R
import de.juloc.jularr.tv.TvLanguage
import de.juloc.jularr.tv.TvTexts
import de.juloc.jularr.tv.subtitles.AppearanceField
import java.util.Locale

/** A text of a panel: one of the app's (the server's version wins, see tvString) or plain data such as a language name. */
sealed interface PlayerText {
    data class Res(@StringRes val id: Int, val args: List<Any> = emptyList()) : PlayerText
    data class Plain(val value: String) : PlayerText
}

internal fun res(@StringRes id: Int, vararg args: Any) = PlayerText.Res(id, args.toList())
internal fun plain(value: String) = PlayerText.Plain(value)

sealed interface RowAction {
    data class Open(val panel: PanelId) : RowAction
    data class Audio(val key: String) : RowAction
    /** A null key turns subtitles off. */
    data class Subtitle(val key: String?) : RowAction
    data class SecondSubtitle(val key: String?) : RowAction
    /** Which of the two subtitles the synchronise panel moves: 0 the first, 1 the second. */
    data class SubtitleSyncTrack(val slot: Int) : RowAction
    data object SubtitleShift : RowAction
    data object LineStartsNow : RowAction
    data class SubtitleTempo(val tempo: Double) : RowAction
    data object SubtitleCustomTempo : RowAction
    data object SubtitleMarkPoint : RowAction
    data object SubtitleApplyPoints : RowAction
    data object SubtitleRestartPoints : RowAction
    data object SubtitleRemember : RowAction
    data object SubtitleReset : RowAction
    data class Appearance(val field: AppearanceField) : RowAction
    data object KeepOriginalStyle : RowAction
    data object ResetAppearance : RowAction
    data class SearchLanguage(val language: String) : RowAction
    data class Offer(val id: String) : RowAction
    /** A line that only says something. */
    data class Note(val id: Int) : RowAction
    data object Offset : RowAction
    data class Tempo(val tempo: Double) : RowAction
    data object CustomTempo : RowAction
    data object MarkPoint : RowAction
    data object ApplyPoints : RowAction
    data object RestartPoints : RowAction
    data object Remember : RowAction
    data object Reset : RowAction
    /** The server's quality id; null follows the device's setting. */
    data class Quality(val id: Int?) : RowAction
    data class Speed(val speed: Float) : RowAction
    data class IntroMode(val mode: Int) : RowAction
    data class CreditsMode(val mode: Int) : RowAction
    data class Autoplay(val on: Boolean) : RowAction
    data class Format(val format: VideoFormat) : RowAction
    data object Phone : RowAction
}

data class PanelRow(
    val action: RowAction,
    val label: PlayerText,
    val value: PlayerText? = null,
    val checked: Boolean = false,
    /** LEFT and RIGHT change the value. */
    val stepper: Boolean = false,
    /** A quiet line above this row. */
    val heading: PlayerText? = null,
    /** What this row chose is still on its way. */
    val isBusy: Boolean = false,
    /** A choice drawn side by side above the list; these come before every other row. */
    val isPill: Boolean = false,
)

enum class VideoFormat { FIT, ZOOM, STRETCH }

/** Everything the panels show. */
data class PanelData(
    val tracks: List<TvV1PlaybackTrack> = emptyList(),
    val selectedAudio: String? = null,
    /** The two-letter codes of the languages the viewer wants to hear and read, which the track menus start with. */
    val wantedAudio: String? = null,
    val wantedSubtitle: String? = null,
    val subtitles: SubtitlePanelData = SubtitlePanelData(),
    val sync: AudioSync = AudioSync(),
    val remember: Boolean = true,
    val firstPoint: SyncPoint? = null,
    val pointProblem: TwoPointResult? = null,
    val positionMs: Long = 0,
    val quality: Int? = null,
    val videoHeight: Int = 0,
    val speed: Float = 1f,
    val speeds: List<Float> = emptyList(),
    val introMode: Int = TvV1SkipModes.BUTTON,
    val creditsMode: Int = TvV1SkipModes.BUTTON,
    val autoplayNext: Boolean = true,
    val format: VideoFormat = VideoFormat.FIT,
)

object PlayerPanels {
    /** The server's PlaybackQuality ids. */
    private const val AUTOMATIC = 1
    private const val ORIGINAL = 2
    private const val HIGH = 3
    private const val SAVER = 4

    fun title(panel: PanelId): PlayerText.Res = res(
        when (panel) {
            PanelId.AUDIO -> R.string.tv_player_audio
            PanelId.SUBTITLES -> R.string.tv_player_subtitles
            PanelId.SETTINGS -> R.string.tv_player_settings
            PanelId.SYNC -> R.string.tv_player_sync
            PanelId.TEMPO -> R.string.tv_player_sync_tempo
            PanelId.TWO_POINT -> R.string.tv_player_sync_two
            PanelId.QUALITY -> R.string.tv_player_quality
            PanelId.SPEED -> R.string.tv_player_speed
            PanelId.APPEARANCE -> R.string.tv_player_appearance
            PanelId.SECOND -> R.string.tv_player_subtitle_second
            PanelId.SUBTITLE_SYNC -> R.string.tv_player_subtitle_sync_title
            PanelId.SUBTITLE_TEMPO -> R.string.tv_player_sync_tempo
            PanelId.SUBTITLE_TWO_POINT -> R.string.tv_player_sync_two
            PanelId.SEARCH, PanelId.SEARCH_RESULTS -> R.string.tv_player_subtitle_search
            PanelId.SKIP -> R.string.tv_player_skip_settings
            PanelId.NEXT_EPISODE -> R.string.tv_player_next
            PanelId.FORMAT -> R.string.tv_player_format
        },
    )

    fun rows(panel: PanelId, data: PanelData, locale: Locale = TvTexts.locale): List<PanelRow> = when (panel) {
        PanelId.AUDIO -> audio(data, locale)
        PanelId.SUBTITLES -> SubtitlePanels.tracks(data.subtitles, data.wantedSubtitle, locale)
        PanelId.APPEARANCE -> SubtitlePanels.appearance(data.subtitles)
        PanelId.SECOND -> SubtitlePanels.second(data.subtitles, data.wantedSubtitle, locale)
        PanelId.SUBTITLE_SYNC -> SubtitlePanels.sync(data.subtitles, locale)
        PanelId.SUBTITLE_TEMPO -> SubtitlePanels.tempo(data.subtitles, locale)
        PanelId.SUBTITLE_TWO_POINT -> SubtitlePanels.twoPoint(data.subtitles)
        PanelId.SEARCH -> SubtitlePanels.languages(locale)
        PanelId.SEARCH_RESULTS -> SubtitlePanels.offers(data.subtitles.search)
        PanelId.SETTINGS -> settings(data, locale)
        PanelId.SYNC -> sync(data, locale)
        PanelId.TEMPO -> tempo(data, locale)
        PanelId.TWO_POINT -> twoPoint(data)
        PanelId.QUALITY -> listOf(null, ORIGINAL, HIGH, SAVER).map {
            PanelRow(RowAction.Quality(it), qualityName(it), checked = data.quality == it)
        }
        PanelId.SPEED -> data.speeds.map {
            PanelRow(RowAction.Speed(it), plain(speedText(it, locale)), checked = it == data.speed)
        }
        PanelId.SKIP -> skip(data)
        PanelId.NEXT_EPISODE -> listOf(true, false).map {
            PanelRow(RowAction.Autoplay(it), autoplayName(it), checked = data.autoplayNext == it)
        }
        PanelId.FORMAT -> VideoFormat.entries.map {
            PanelRow(RowAction.Format(it), formatName(it), checked = data.format == it)
        }
    }

    fun languageName(track: TvV1PlaybackTrack, locale: Locale = TvTexts.locale): String {
        val code = track.language?.takeIf { it.isNotBlank() }
            ?: return track.title?.takeIf { it.isNotBlank() } ?: track.key
        return Locale.forLanguageTag(TvLanguage.code(code)).getDisplayLanguage(locale)
            .takeIf { it.isNotBlank() && !it.equals(code, ignoreCase = true) }
            ?.replaceFirstChar { it.titlecase(locale) }
            ?: code
    }

    /** A track menu's order: the wanted language, then the app's, then the rest, each as the file has it. */
    fun ordered(tracks: List<TvV1PlaybackTrack>, wanted: String?, locale: Locale): List<TvV1PlaybackTrack> {
        val app = TvLanguage.code(locale.language)
        return tracks.sortedBy {
            when (it.language?.let(TvLanguage::code)) {
                null -> 2
                wanted -> 0
                app -> 1
                else -> 2
            }
        }
    }

    fun channelText(channels: Int?): String? = when (channels) {
        null -> null
        1 -> "1.0"
        2 -> "2.0"
        6 -> "5.1"
        8 -> "7.1"
        else -> channels.toString()
    }

    private fun audio(data: PanelData, locale: Locale): List<PanelRow> {
        val tracks = ordered(data.tracks.filter { it.isAudio && it.isSupported }, data.wantedAudio, locale).map {
            PanelRow(
                RowAction.Audio(it.key),
                plain(languageName(it, locale)),
                channelText(it.channels)?.let(::plain),
                checked = it.key == data.selectedAudio,
            )
        }
        return tracks + PanelRow(
            RowAction.Open(PanelId.SYNC),
            res(R.string.tv_player_sync),
            syncSummary(data.sync, locale),
            heading = res(R.string.tv_player_sync_hint),
        )
    }

    private fun settings(data: PanelData, locale: Locale): List<PanelRow> = listOfNotNull(
        PanelRow(RowAction.Open(PanelId.QUALITY), res(R.string.tv_player_quality), qualityName(data.quality, data.videoHeight)),
        if (data.speeds.size > 1) {
            PanelRow(RowAction.Open(PanelId.SPEED), res(R.string.tv_player_speed), plain(speedText(data.speed, locale)))
        } else null,
        PanelRow(
            RowAction.Open(PanelId.APPEARANCE),
            res(R.string.tv_player_style),
            SubtitlePanels.appearanceSummary(data.subtitles.appearance),
        ),
        PanelRow(RowAction.Open(PanelId.SYNC), res(R.string.tv_player_sync), syncSummary(data.sync, locale)),
        PanelRow(RowAction.Open(PanelId.SKIP), res(R.string.tv_player_skip_settings), skipName(data.introMode)),
        PanelRow(RowAction.Open(PanelId.NEXT_EPISODE), res(R.string.tv_player_next), autoplayName(data.autoplayNext)),
        PanelRow(RowAction.Open(PanelId.FORMAT), res(R.string.tv_player_format), formatName(data.format)),
        PanelRow(RowAction.Phone, res(R.string.tv_player_phone_remote)),
    )

    private fun sync(data: PanelData, locale: Locale): List<PanelRow> = listOf(
        offsetRow(data.sync),
        PanelRow(RowAction.Open(PanelId.TEMPO), res(R.string.tv_player_sync_tempo), tempoName(data.sync.tempo, locale)),
        PanelRow(
            RowAction.Open(PanelId.TWO_POINT),
            res(R.string.tv_player_sync_two),
            res(R.string.tv_player_sync_assistant),
            heading = res(R.string.tv_player_sync_drift),
        ),
        PanelRow(RowAction.Remember, res(R.string.tv_player_sync_remember), checked = data.remember),
        PanelRow(RowAction.Reset, res(R.string.tv_player_sync_reset)),
    )

    private fun offsetRow(sync: AudioSync, heading: PlayerText? = null) = PanelRow(
        RowAction.Offset,
        res(R.string.tv_player_sync_offset),
        plain(AudioSyncMath.offsetText(sync.offsetMs)),
        stepper = true,
        heading = heading,
    )

    private fun tempo(data: PanelData, locale: Locale): List<PanelRow> {
        val tempo = data.sync.tempo
        val presets = AudioSyncMath.presets.map {
            PanelRow(RowAction.Tempo(it), presetName(it), presetNote(it), checked = tempo == it)
        }
        val own = tempo !in AudioSyncMath.presets
        return presets + PanelRow(
            RowAction.CustomTempo,
            res(R.string.tv_player_tempo_custom),
            if (own) plain(AudioSyncMath.tempoText(tempo, locale)) else res(R.string.tv_player_tempo_steps),
            checked = own,
            stepper = true,
        )
    }

    private fun twoPoint(data: PanelData): List<PanelRow> {
        val first = data.firstPoint
            ?: return listOf(
                offsetRow(data.sync, res(R.string.tv_player_two_step1)),
                PanelRow(RowAction.MarkPoint, res(R.string.tv_player_two_mark)),
            )
        val problem = when (data.pointProblem) {
            TwoPointResult.TooClose -> res(R.string.tv_player_two_too_close)
            TwoPointResult.DoesNotFit -> res(R.string.tv_player_two_no_fit)
            else -> res(R.string.tv_player_two_step2)
        }
        return listOf(
            offsetRow(data.sync, problem),
            PanelRow(RowAction.ApplyPoints, res(R.string.tv_player_two_apply), plain(PlayerFormat.time(first.videoMs))),
            PanelRow(RowAction.RestartPoints, res(R.string.tv_player_two_restart)),
        )
    }

    private fun skip(data: PanelData): List<PanelRow> {
        val modes = listOf(TvV1SkipModes.OFF, TvV1SkipModes.BUTTON, TvV1SkipModes.AUTOMATIC)
        return modes.mapIndexed { index, mode ->
            PanelRow(
                RowAction.IntroMode(mode),
                skipName(mode),
                checked = data.introMode == mode,
                heading = if (index == 0) res(R.string.tv_player_intro) else null,
            )
        } + modes.mapIndexed { index, mode ->
            PanelRow(
                RowAction.CreditsMode(mode),
                skipName(mode),
                checked = data.creditsMode == mode,
                heading = if (index == 0) res(R.string.tv_player_credits) else null,
            )
        }
    }

    fun syncSummary(sync: AudioSync, locale: Locale = TvTexts.locale): PlayerText = when {
        sync.isNeutral -> res(R.string.tv_player_off)
        sync.tempo == 1.0 -> plain(AudioSyncMath.offsetText(sync.offsetMs, locale))
        sync.offsetMs == 0 -> plain(AudioSyncMath.tempoText(sync.tempo, locale))
        else -> plain(AudioSyncMath.offsetText(sync.offsetMs, locale) + " · " + AudioSyncMath.tempoText(sync.tempo, locale))
    }

    internal fun tempoName(tempo: Double, locale: Locale): PlayerText =
        if (tempo in AudioSyncMath.presets) presetName(tempo) else plain(AudioSyncMath.tempoText(tempo, locale))

    internal fun presetName(tempo: Double) = res(
        when (tempo) {
            AudioSyncMath.PAL_TO_FILM -> R.string.tv_player_tempo_25_23
            AudioSyncMath.FILM_TO_PAL -> R.string.tv_player_tempo_23_25
            AudioSyncMath.FPS24_TO_PAL -> R.string.tv_player_tempo_24_25
            AudioSyncMath.PAL_TO_FPS24 -> R.string.tv_player_tempo_25_24
            else -> R.string.tv_player_off
        },
    )

    private fun presetNote(tempo: Double): PlayerText? = when (tempo) {
        AudioSyncMath.PAL_TO_FILM -> res(R.string.tv_player_tempo_pal_to_film)
        AudioSyncMath.FILM_TO_PAL -> res(R.string.tv_player_tempo_film_to_pal)
        else -> null
    }

    private fun qualityName(quality: Int?, height: Int = 0): PlayerText {
        val name = res(
            when (quality) {
                ORIGINAL -> R.string.tv_player_quality_original
                HIGH -> R.string.tv_player_quality_high
                SAVER -> R.string.tv_player_quality_saver
                AUTOMATIC, null -> R.string.tv_player_quality_auto
                else -> R.string.tv_player_quality_auto
            },
        )
        return if (height > 0) res(R.string.tv_player_quality_value, name, height) else name
    }

    fun speedText(speed: Float, locale: Locale): String {
        val text = if (speed * 10 % 1f == 0f) String.format(locale, "%.1f", speed) else String.format(locale, "%.2f", speed)
        return "$text\u00d7"
    }

    private fun skipName(mode: Int) = res(
        when (mode) {
            TvV1SkipModes.OFF -> R.string.tv_player_off
            TvV1SkipModes.AUTOMATIC -> R.string.tv_player_automatic
            else -> R.string.tv_player_skip_button
        },
    )

    private fun autoplayName(on: Boolean) = res(if (on) R.string.tv_player_automatic else R.string.tv_player_off)

    private fun formatName(format: VideoFormat) = res(
        when (format) {
            VideoFormat.FIT -> R.string.tv_player_format_fit
            VideoFormat.ZOOM -> R.string.tv_player_format_zoom
            VideoFormat.STRETCH -> R.string.tv_player_format_stretch
        },
    )
}
