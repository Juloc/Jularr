package de.juloc.jularr.tv.player

import de.juloc.jularr.core.api.playbackextras.TvV1PlaybackTrack
import de.juloc.jularr.core.api.playbackextras.TvV1SubtitleOffer
import de.juloc.jularr.core.player.subtitles.SubtitleTiming
import de.juloc.jularr.tv.R
import de.juloc.jularr.tv.subtitles.AppearanceField
import de.juloc.jularr.tv.subtitles.SearchStatus
import de.juloc.jularr.tv.subtitles.SecondPlace
import de.juloc.jularr.tv.subtitles.SubtitleAppearance
import de.juloc.jularr.tv.subtitles.SubtitleBackground
import de.juloc.jularr.tv.subtitles.SubtitleColor
import de.juloc.jularr.tv.subtitles.SubtitleOutline
import de.juloc.jularr.tv.subtitles.SubtitlePosition
import de.juloc.jularr.tv.subtitles.SubtitleSearch
import de.juloc.jularr.tv.subtitles.SubtitleServer
import de.juloc.jularr.tv.subtitles.SubtitleSize
import de.juloc.jularr.tv.subtitles.SubtitleSync
import java.util.Locale

/** Everything the subtitle panels show. */
data class SubtitlePanelData(
    val tracks: List<TvV1PlaybackTrack> = emptyList(),
    val first: String? = null,
    val second: String? = null,
    /** The state of the track the synchronise panel moves: the second when [isSyncSecond]. */
    val sync: SubtitleSync = SubtitleSync(),
    val isSyncSecond: Boolean = false,
    val firstTiming: SubtitleTiming = SubtitleTiming(),
    val appearance: SubtitleAppearance = SubtitleAppearance(),
    val server: SubtitleServer = SubtitleServer(),
    val search: SubtitleSearch = SubtitleSearch(),
    /** The chosen tracks that are still on their way. */
    val loading: Set<String> = emptySet(),
    /** "Line starts now" just found no line to take. */
    val isNoLineNear: Boolean = false,
)

/** The rows of the subtitle panels. */
internal object SubtitlePanels {
    private val SEARCH_LANGUAGES = listOf("de", "en", "ja", "fr", "es", "it")
    private val hardOfHearing = Regex("""\b(SDH|CC)\b|hearing|hörgesch""", RegexOption.IGNORE_CASE)

    fun tracks(data: SubtitlePanelData, wanted: String?, locale: Locale): List<PanelRow> {
        val off = PanelRow(RowAction.Subtitle(null), res(R.string.tv_player_off), checked = data.first == null)
        val tracks = PlayerPanels.ordered(data.tracks, wanted, locale).map {
            PanelRow(
                RowAction.Subtitle(it.key),
                plain(PlayerPanels.languageName(it, locale)),
                note(it, data.appearance.keepOriginalStyle),
                checked = it.key == data.first,
                isBusy = it.key in data.loading,
            )
        }
        val more = buildList {
            if (data.first != null && others(data).isNotEmpty()) {
                val second = data.tracks.firstOrNull { it.key == data.second }
                add(
                    PanelRow(
                        RowAction.Open(PanelId.SECOND),
                        res(R.string.tv_player_subtitle_second),
                        second?.let { plain(PlayerPanels.languageName(it, locale)) } ?: res(R.string.tv_player_off),
                    ),
                )
            }
            if (data.first != null) {
                add(PanelRow(RowAction.Open(PanelId.SUBTITLE_SYNC), res(R.string.tv_player_subtitle_sync), syncSummary(data.firstTiming, locale)))
            }
            add(PanelRow(RowAction.Open(PanelId.APPEARANCE), res(R.string.tv_player_appearance), appearanceSummary(data.appearance)))
            if (data.server.canSearch) add(PanelRow(RowAction.Open(PanelId.SEARCH), res(R.string.tv_player_subtitle_search)))
        }
        return listOf(off) + tracks + more.mapIndexed { index, row ->
            if (index == 0) row.copy(heading = res(R.string.tv_player_more)) else row
        }
    }

    /** What can show beside the first: any other text track. */
    private fun others(data: SubtitlePanelData) = data.tracks.filter { it.key != data.first && !it.isPicture }

    fun second(data: SubtitlePanelData, wanted: String?, locale: Locale): List<PanelRow> {
        val off = PanelRow(RowAction.SecondSubtitle(null), res(R.string.tv_player_off), checked = data.second == null)
        val tracks = PlayerPanels.ordered(others(data), wanted, locale).map {
            PanelRow(
                RowAction.SecondSubtitle(it.key),
                plain(PlayerPanels.languageName(it, locale)),
                note(it, original = false),
                checked = it.key == data.second,
                isBusy = it.key in data.loading,
            )
        }
        val look = data.appearance
        return listOf(off) + tracks + listOf(
            stepper(AppearanceField.SECOND_PLACE, R.string.tv_player_subtitle_place, placeName(look.secondPlace))
                .copy(heading = res(R.string.tv_player_subtitle_display)),
            stepper(AppearanceField.SECOND_SIZE, R.string.tv_player_style_size, sizeName(look.secondSize)),
            stepper(AppearanceField.SECOND_COLOR, R.string.tv_player_style_color, colorName(look.secondColor)),
        )
    }

    fun sync(data: SubtitlePanelData, locale: Locale): List<PanelRow> {
        val timing = data.sync.timing
        return trackPills(data, locale) + listOfNotNull(
            shiftRow(data.sync),
            PanelRow(
                RowAction.LineStartsNow,
                res(R.string.tv_player_line_now),
                res(if (data.isNoLineNear) R.string.tv_player_line_none else R.string.tv_player_press_ok),
            ),
            PanelRow(
                RowAction.Open(PanelId.SUBTITLE_TEMPO),
                res(R.string.tv_player_sync_tempo),
                if (timing.tempo == 1.0) res(R.string.tv_player_off) else PlayerPanels.tempoName(timing.tempo, locale),
            ),
            PanelRow(
                RowAction.Open(PanelId.SUBTITLE_TWO_POINT),
                res(R.string.tv_player_sync_two),
                res(R.string.tv_player_sync_assistant),
                heading = res(R.string.tv_player_subtitle_drift),
            ),
            if (data.server.canRemember) {
                PanelRow(RowAction.SubtitleRemember, res(R.string.tv_player_sync_remember), checked = data.sync.remember)
            } else {
                null
            },
            PanelRow(RowAction.SubtitleReset, res(R.string.tv_player_sync_reset)),
        )
    }

    /** With two subtitles on, the choice of the one that is moved. */
    private fun trackPills(data: SubtitlePanelData, locale: Locale): List<PanelRow> {
        val chosen = listOf(data.first, data.second).map { key -> data.tracks.firstOrNull { it.key == key } }
        if (chosen.any { it == null }) return emptyList()
        return chosen.filterNotNull().mapIndexed { slot, track ->
            val label = if (slot == 0) R.string.tv_player_subtitle_sync_first else R.string.tv_player_subtitle_sync_second
            PanelRow(
                RowAction.SubtitleSyncTrack(slot),
                res(label, PlayerPanels.languageName(track, locale)),
                checked = data.isSyncSecond == (slot == 1),
                isPill = true,
            )
        }
    }

    fun tempo(data: SubtitlePanelData, locale: Locale): List<PanelRow> {
        val tempo = data.sync.timing.tempo
        val presets = AudioSyncMath.presets.map {
            PanelRow(RowAction.SubtitleTempo(it), PlayerPanels.presetName(it), checked = tempo == it)
        }
        val own = tempo !in AudioSyncMath.presets
        return presets + PanelRow(
            RowAction.SubtitleCustomTempo,
            res(R.string.tv_player_tempo_custom),
            if (own) plain(AudioSyncMath.tempoText(tempo, locale)) else res(R.string.tv_player_tempo_steps),
            checked = own,
            stepper = true,
        )
    }

    fun twoPoint(data: SubtitlePanelData): List<PanelRow> {
        val first = data.sync.firstPoint
            ?: return listOf(
                shiftRow(data.sync).copy(heading = res(R.string.tv_player_subtitle_two_step1)),
                PanelRow(RowAction.SubtitleMarkPoint, res(R.string.tv_player_two_mark)),
            )
        val problem = when (data.sync.problem) {
            TwoPointResult.TooClose -> res(R.string.tv_player_two_too_close)
            TwoPointResult.DoesNotFit -> res(R.string.tv_player_two_no_fit)
            else -> res(R.string.tv_player_two_step2)
        }
        return listOf(
            shiftRow(data.sync).copy(heading = problem),
            PanelRow(RowAction.SubtitleApplyPoints, res(R.string.tv_player_two_apply), plain(PlayerFormat.time(first.videoMs))),
            PanelRow(RowAction.SubtitleRestartPoints, res(R.string.tv_player_two_restart)),
        )
    }

    fun appearance(data: SubtitlePanelData): List<PanelRow> {
        val look = data.appearance
        return listOf(
            stepper(AppearanceField.SIZE, R.string.tv_player_style_size, sizeName(look.size)),
            stepper(AppearanceField.COLOR, R.string.tv_player_style_color, colorName(look.color)),
            stepper(AppearanceField.BACKGROUND, R.string.tv_player_style_background, backgroundName(look.background)),
            stepper(AppearanceField.OUTLINE, R.string.tv_player_style_outline, outlineName(look.outline)),
            stepper(AppearanceField.POSITION, R.string.tv_player_style_position, positionName(look.position)),
            PanelRow(
                RowAction.KeepOriginalStyle,
                res(R.string.tv_player_keep_style),
                checked = look.keepOriginalStyle,
                heading = res(R.string.tv_player_original_heading),
            ),
            PanelRow(RowAction.ResetAppearance, res(R.string.tv_player_sync_reset)),
        )
    }

    fun languages(locale: Locale): List<PanelRow> = (listOf(locale.language) + SEARCH_LANGUAGES).distinct()
        .filter { it.isNotBlank() }
        .map { code ->
            val name = Locale.forLanguageTag(code).getDisplayLanguage(locale).replaceFirstChar { it.titlecase(locale) }
            PanelRow(RowAction.SearchLanguage(code), plain(name))
        }

    fun offers(search: SubtitleSearch): List<PanelRow> {
        fun note(text: Int) = PanelRow(RowAction.Note(text), res(text))
        val notice = when (search.status) {
            SearchStatus.IDLE, SearchStatus.RUNNING -> note(R.string.tv_player_search_running)
            SearchStatus.FAILED -> note(R.string.tv_player_search_failed)
            SearchStatus.LIMITED -> note(R.string.tv_player_search_limited)
            SearchStatus.DOWNLOAD_FAILED -> note(R.string.tv_player_download_failed)
            SearchStatus.DONE -> if (search.offers.isEmpty()) note(R.string.tv_player_search_none) else null
        }
        return listOfNotNull(notice) + search.offers.map { offer(it, search.downloading == it.id) }
    }

    private fun offer(offer: TvV1SubtitleOffer, loading: Boolean): PanelRow {
        val source = offer.provider
        val value = when {
            loading -> res(R.string.tv_player_search_loading)
            offer.isHearingImpaired -> res(R.string.tv_player_subtitle_sdh)
            else -> plain(source)
        }
        return PanelRow(RowAction.Offer(offer.id), plain(offer.releaseName.ifBlank { source }), value)
    }

    fun appearanceSummary(look: SubtitleAppearance): PlayerText =
        res(R.string.tv_player_style_value, sizeName(look.size), colorName(look.color))

    private fun syncSummary(timing: SubtitleTiming, locale: Locale): PlayerText {
        return if (timing.tempo == 1.0) {
            plain(AudioSyncMath.offsetText(timing.offsetMs, locale))
        } else {
            PlayerPanels.syncSummary(AudioSync(timing.offsetMs, timing.tempo), locale)
        }
    }

    private fun shiftRow(sync: SubtitleSync) = PanelRow(
        RowAction.SubtitleShift,
        res(R.string.tv_player_sync_offset),
        plain(AudioSyncMath.offsetText(sync.timing.offsetMs)),
        stepper = true,
    )

    private fun stepper(field: AppearanceField, label: Int, value: PlayerText) =
        PanelRow(RowAction.Appearance(field), res(label), value, stepper = true)

    private fun note(track: TvV1PlaybackTrack, original: Boolean): PlayerText? = when {
        track.isForced -> res(R.string.tv_player_subtitle_forced)
        track.title?.let(hardOfHearing::containsMatchIn) == true -> res(R.string.tv_player_subtitle_sdh)
        track.isStyled && original -> res(R.string.tv_player_subtitle_original)
        track.language != null -> track.title?.takeIf { it.isNotBlank() }?.let(::plain)
        else -> null
    }

    private fun sizeName(size: SubtitleSize) = res(
        when (size) {
            SubtitleSize.SMALL -> R.string.tv_player_size_small
            SubtitleSize.MEDIUM -> R.string.tv_player_size_medium
            SubtitleSize.LARGE -> R.string.tv_player_size_large
            SubtitleSize.HUGE -> R.string.tv_player_size_huge
        },
    )

    private fun colorName(color: SubtitleColor) = res(
        when (color) {
            SubtitleColor.WHITE -> R.string.tv_player_color_white
            SubtitleColor.YELLOW -> R.string.tv_player_color_yellow
            SubtitleColor.GREY -> R.string.tv_player_color_grey
        },
    )

    private fun backgroundName(background: SubtitleBackground) = res(
        when (background) {
            SubtitleBackground.OFF -> R.string.tv_player_off
            SubtitleBackground.LIGHT -> R.string.tv_player_background_light
            SubtitleBackground.DARK -> R.string.tv_player_background_dark
            SubtitleBackground.BLACK -> R.string.tv_player_background_black
        },
    )

    private fun outlineName(outline: SubtitleOutline) = res(
        when (outline) {
            SubtitleOutline.NONE -> R.string.tv_player_off
            SubtitleOutline.SHADOW -> R.string.tv_player_outline_shadow
            SubtitleOutline.OUTLINE -> R.string.tv_player_outline_line
        },
    )

    private fun positionName(position: SubtitlePosition) = res(
        when (position) {
            SubtitlePosition.BOTTOM -> R.string.tv_player_position_bottom
            SubtitlePosition.RAISED -> R.string.tv_player_position_raised
            SubtitlePosition.HIGH -> R.string.tv_player_position_high
        },
    )

    private fun placeName(place: SecondPlace) = res(
        when (place) {
            SecondPlace.ABOVE -> R.string.tv_player_subtitle_place_above
            SecondPlace.TOP -> R.string.tv_player_subtitle_place_top
        },
    )
}
