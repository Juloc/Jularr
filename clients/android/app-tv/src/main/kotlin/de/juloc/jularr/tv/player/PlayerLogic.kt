package de.juloc.jularr.tv.player

import de.juloc.jularr.core.model.ClientMediaSegment
import de.juloc.jularr.tv.R

/** All key handling of the player as pure functions, so it can be tested without a TV. */
object PlayerLogic {
    /** A speed the player does not offer counts as 1x. */
    fun offeredSpeed(speed: Float, offered: List<Float>): Float =
        speed.takeIf { it > 0f && offered.any { value -> kotlin.math.abs(value - it) < 0.01f } } ?: 1f

    /** A held key moves faster through a long film. */
    fun seekTarget(fromMs: Long, direction: Int, repeat: Int, durationMs: Long, backMs: Long, forwardMs: Long): Long {
        val factor = when {
            repeat < 4 -> 1
            repeat < 12 -> 3
            else -> 6
        }
        val step = if (direction < 0) -backMs else forwardMs
        return (fromMs + step * factor).coerceIn(0L, durationMs.coerceAtLeast(0L))
    }

    /** The chapter that runs at [positionMs]; the first one before any has started. */
    fun chapterAt(starts: List<Long>, positionMs: Long): Int = starts.indexOfLast { it <= positionMs }.coerceAtLeast(0)

    /** A chapter's own name; files often only say "Chapter 3", and that number the app shows in the viewer's language itself. */
    fun ownChapterTitle(title: String?): String? = title?.trim()?.takeIf { it.isNotEmpty() && !COUNTED_CHAPTER.matches(it) }

    private val COUNTED_CHAPTER = Regex("""(?:chapter|kapitel|chapitre|cap[ií]tulo|capitolo)?\s*\d+""", RegexOption.IGNORE_CASE)

    /**
     * Which of the player's [groups] audio groups carries the server's chosen track: the one at the same place, when both
     * sides count as many tracks. Null leaves the player's own choice (one track, or lists that do not match).
     */
    fun audioGroup(serverKeys: List<String>, chosen: String?, groups: Int): Int? {
        if (groups < 2 || groups != serverKeys.size) return null
        // Server keys are "s<stream index>", and the file's groups come in stream order.
        return serverKeys.sortedBy { it.drop(1).toIntOrNull() }.indexOf(chosen).takeIf { it >= 0 }
    }

    fun activeSkipSegment(segments: List<ClientMediaSegment>, positionMs: Long): ClientMediaSegment? =
        segments.firstOrNull { it.canSkip && positionMs >= it.startMs && positionMs < it.endMs }

    /** When the end card may show: from the credits on, else once the video has ended. */
    fun endCardDue(hasNext: Boolean, ended: Boolean, creditsStartMs: Long?, positionMs: Long, creditsWatched: Boolean): Boolean =
        hasNext && (ended || (!creditsWatched && creditsStartMs != null && positionMs >= creditsStartMs))

    /** The bottom row, left to right: only what this video has. */
    fun bottomRow(hasPrevious: Boolean, hasNext: Boolean): List<PlayerFocus> = buildList {
        if (hasPrevious) add(PlayerFocus.PREVIOUS)
        add(PlayerFocus.PLAY)
        if (hasNext) add(PlayerFocus.NEXT)
        add(PlayerFocus.AUDIO)
        add(PlayerFocus.SUBTITLES)
        add(PlayerFocus.SETTINGS)
    }

    /** The row the open panel stands on. */
    fun panelRow(page: PanelPage, rows: List<PanelRow>): Int = when {
        page.row in rows.indices -> page.row
        else -> rows.indexOfFirst { it.checked && !it.isPill && it.action !in SWITCHES }.takeIf { it >= 0 }
            ?: rows.indexOfFirst { !it.isPill }.coerceAtLeast(0)
    }

    /** Ticked rows that switch something on, unlike the ticked choice of a list. */
    private val SWITCHES = setOf(RowAction.Remember, RowAction.SubtitleRemember, RowAction.KeepOriginalStyle)

    fun autoHide(ui: PlayerUi, isPlaying: Boolean): PlayerUi =
        if (isPlaying && ui.controls && ui.panels.isEmpty() && ui.chapter == null && ui.previewMs == null) ui.copy(controls = false) else ui

    /** BACK: end card, panel or sub-list, chapter row, preview, controls, then leave. */
    fun back(ui: PlayerUi, ended: Boolean = false): PlayerStep = when {
        ui.endCard != null && ended -> PlayerStep(ui, listOf(PlayerEffect.Exit))
        ui.endCard != null -> PlayerStep(watchCredits(ui))
        ui.panels.isNotEmpty() -> PlayerStep(ui.copy(panels = ui.panels.dropLast(1)))
        ui.chapter != null -> PlayerStep(ui.copy(chapter = null))
        ui.previewMs != null -> PlayerStep(ui.copy(previewMs = null))
        ui.controls -> PlayerStep(ui.copy(controls = false))
        else -> PlayerStep(ui, listOf(PlayerEffect.Exit))
    }

    fun key(ui: PlayerUi, key: PlayerKey, context: PlayerContext, repeat: Int = 0): PlayerStep {
        when (key) {
            PlayerKey.PLAY_PAUSE -> return PlayerStep(shown(ui), listOf(PlayerEffect.TogglePlayback))
            PlayerKey.PLAY -> return PlayerStep(shown(ui), listOf(PlayerEffect.Play))
            PlayerKey.PAUSE -> return PlayerStep(shown(ui), listOf(PlayerEffect.Pause))
            else -> Unit
        }
        return when {
            ui.endCard != null -> endCardKey(ui, key)
            ui.panels.isNotEmpty() -> panelKey(ui, key, context, repeat)
            ui.chapter != null -> chapterKey(ui, ui.chapter, key, context)
            !ui.controls -> hiddenKey(ui, key, context, repeat)
            else -> controlKey(ui, key, context, repeat)
        }
    }

    /** Seeks to where the knob stands, as OK does and a short pause does. */
    fun commitPreview(ui: PlayerUi): PlayerStep {
        val target = ui.previewMs ?: return PlayerStep(ui)
        return PlayerStep(ui.copy(previewMs = null), listOf(PlayerEffect.SeekTo(target)))
    }

    private fun shown(ui: PlayerUi): PlayerUi = if (ui.controls || ui.endCard != null) ui else ui.copy(controls = true, focus = PlayerFocus.BAR)

    private fun watchCredits(ui: PlayerUi) = ui.copy(endCard = null, creditsWatched = true)

    private fun endCardKey(ui: PlayerUi, key: PlayerKey): PlayerStep = when (key) {
        PlayerKey.LEFT -> PlayerStep(ui.copy(endCard = EndCardButton.PLAY_NEXT))
        PlayerKey.RIGHT -> PlayerStep(ui.copy(endCard = EndCardButton.WATCH_CREDITS))
        PlayerKey.OK ->
            if (ui.endCard == EndCardButton.PLAY_NEXT) PlayerStep(ui, listOf(PlayerEffect.NextEpisode))
            else PlayerStep(watchCredits(ui))
        else -> PlayerStep(ui)
    }

    private fun hiddenKey(ui: PlayerUi, key: PlayerKey, context: PlayerContext, repeat: Int): PlayerStep {
        if (key == PlayerKey.OK && context.skipVisible) return PlayerStep(ui, listOf(PlayerEffect.SkipSegment))
        val visible = ui.copy(controls = true, focus = PlayerFocus.BAR)
        return when (key) {
            PlayerKey.LEFT -> PlayerStep(preview(visible, -1, context, repeat))
            PlayerKey.RIGHT -> PlayerStep(preview(visible, 1, context, repeat))
            else -> PlayerStep(visible)
        }
    }

    private fun preview(ui: PlayerUi, direction: Int, context: PlayerContext, repeat: Int): PlayerUi {
        if (context.durationMs <= 0) return ui
        val from = ui.previewMs ?: context.positionMs
        return ui.copy(previewMs = seekTarget(from, direction, repeat, context.durationMs, context.backMs, context.forwardMs))
    }

    private fun controlKey(ui: PlayerUi, key: PlayerKey, context: PlayerContext, repeat: Int): PlayerStep {
        val row = bottomRow(context.hasPrevious, context.hasNext)
        // The pill or a button can go away under the remote.
        val focus = when {
            ui.focus == PlayerFocus.SKIP && !context.skipVisible -> PlayerFocus.BAR
            ui.focus > PlayerFocus.BAR && ui.focus !in row -> PlayerFocus.PLAY
            else -> ui.focus
        }
        val above = if (context.skipVisible) PlayerFocus.SKIP else PlayerFocus.BACK
        fun go(to: PlayerFocus) = PlayerStep(ui.copy(focus = to))
        return when (focus) {
            PlayerFocus.BAR -> when (key) {
                PlayerKey.LEFT -> PlayerStep(preview(ui.copy(focus = focus), -1, context, repeat))
                PlayerKey.RIGHT -> PlayerStep(preview(ui.copy(focus = focus), 1, context, repeat))
                PlayerKey.OK ->
                    if (ui.previewMs != null) commitPreview(ui) else PlayerStep(ui, listOf(PlayerEffect.TogglePlayback))
                PlayerKey.UP, PlayerKey.DOWN -> {
                    val moved = commitPreview(ui)
                    moved.copy(ui = moved.ui.copy(focus = if (key == PlayerKey.UP) above else PlayerFocus.PLAY))
                }
                else -> PlayerStep(ui)
            }
            PlayerFocus.SKIP -> when (key) {
                PlayerKey.OK -> PlayerStep(ui.copy(focus = PlayerFocus.BAR), listOf(PlayerEffect.SkipSegment))
                PlayerKey.UP -> go(PlayerFocus.BACK)
                PlayerKey.DOWN, PlayerKey.LEFT -> go(PlayerFocus.BAR)
                else -> go(focus)
            }
            PlayerFocus.BACK -> when (key) {
                PlayerKey.OK -> PlayerStep(ui, listOf(PlayerEffect.Exit))
                PlayerKey.DOWN -> go(if (context.skipVisible) PlayerFocus.SKIP else PlayerFocus.BAR)
                else -> go(focus)
            }
            else -> when (key) {
                PlayerKey.LEFT -> go(row[(row.indexOf(focus) - 1).coerceAtLeast(0)])
                PlayerKey.RIGHT -> go(row[(row.indexOf(focus) + 1).coerceAtMost(row.lastIndex)])
                PlayerKey.UP -> go(PlayerFocus.BAR)
                // The chapters lie one step below the buttons.
                PlayerKey.DOWN ->
                    if (context.chapterStarts.isEmpty()) go(focus)
                    else PlayerStep(ui.copy(focus = focus, chapter = chapterAt(context.chapterStarts, context.positionMs)))
                PlayerKey.OK -> press(ui.copy(focus = focus), context)
                else -> go(focus)
            }
        }
    }

    private fun press(ui: PlayerUi, context: PlayerContext): PlayerStep = when (ui.focus) {
        PlayerFocus.PREVIOUS -> PlayerStep(ui, listOf(PlayerEffect.PreviousEpisode))
        PlayerFocus.PLAY -> PlayerStep(ui, listOf(PlayerEffect.TogglePlayback))
        PlayerFocus.NEXT -> PlayerStep(ui, listOf(PlayerEffect.NextEpisode))
        PlayerFocus.AUDIO -> PlayerStep(ui.copy(panels = listOf(PanelPage(PanelId.AUDIO))))
        PlayerFocus.SUBTITLES -> PlayerStep(ui.copy(panels = listOf(PanelPage(PanelId.SUBTITLES))))
        PlayerFocus.SETTINGS -> PlayerStep(ui.copy(panels = listOf(PanelPage(PanelId.SETTINGS))))
        else -> PlayerStep(ui)
    }

    private fun chapterKey(ui: PlayerUi, chapter: Int, key: PlayerKey, context: PlayerContext): PlayerStep {
        val last = context.chapterStarts.lastIndex
        if (last < 0) return PlayerStep(ui.copy(chapter = null))
        return when (key) {
            PlayerKey.LEFT -> PlayerStep(ui.copy(chapter = (chapter - 1).coerceAtLeast(0)))
            PlayerKey.RIGHT -> PlayerStep(ui.copy(chapter = (chapter + 1).coerceAtMost(last)))
            PlayerKey.UP -> PlayerStep(ui.copy(chapter = null))
            PlayerKey.OK -> PlayerStep(
                ui.copy(chapter = null, focus = PlayerFocus.BAR),
                listOf(PlayerEffect.SeekTo(context.chapterStarts[chapter.coerceIn(0, last)])),
            )
            else -> PlayerStep(ui)
        }
    }

    private fun panelKey(ui: PlayerUi, key: PlayerKey, context: PlayerContext, repeat: Int): PlayerStep {
        val page = ui.panels.last()
        val rows = context.rows
        if (rows.isEmpty()) return PlayerStep(ui)
        val index = panelRow(page, rows)
        val row = rows[index]
        fun stand(at: Int) = ui.copy(panels = ui.panels.dropLast(1) + page.copy(row = at))
        val pills = rows.count { it.isPill }
        // The pills stand side by side: LEFT and RIGHT move along them, DOWN leads into the list.
        if (row.isPill) return when (key) {
            PlayerKey.LEFT -> PlayerStep(stand((index - 1).coerceAtLeast(0)))
            PlayerKey.RIGHT -> PlayerStep(stand((index + 1).coerceAtMost(pills - 1)))
            PlayerKey.DOWN -> PlayerStep(stand(pills.coerceAtMost(rows.lastIndex)))
            PlayerKey.OK -> activate(stand(index), row)
            else -> PlayerStep(ui)
        }
        return when (key) {
            // From the top of the list the remote lands on the chosen pill.
            PlayerKey.UP -> PlayerStep(
                stand(if (pills > 0 && index == pills) rows.indexOfFirst { it.isPill && it.checked }.coerceAtLeast(0) else (index - 1).coerceAtLeast(0)),
            )
            PlayerKey.DOWN -> PlayerStep(stand((index + 1).coerceAtMost(rows.lastIndex)))
            PlayerKey.LEFT, PlayerKey.RIGHT ->
                if (!row.stepper) PlayerStep(stand(index))
                else PlayerStep(stand(index), listOf(PlayerEffect.Adjust(row.action, if (key == PlayerKey.LEFT) -1 else 1, repeat)))
            PlayerKey.OK -> activate(stand(index), row)
            else -> PlayerStep(ui)
        }
    }

    private fun activate(ui: PlayerUi, row: PanelRow): PlayerStep {
        val action = row.action
        if (action is RowAction.Open) return PlayerStep(ui.copy(panels = ui.panels + PanelPage(action.panel)))
        if (row.stepper || action is RowAction.Note) return PlayerStep(ui)
        val next = when (action) {
            // A track is the whole visit: the panel closes. So does the first point, to let the viewer move on in the film.
            is RowAction.Audio, is RowAction.Subtitle -> ui.copy(panels = emptyList())
            RowAction.MarkPoint, RowAction.SubtitleMarkPoint -> ui.copy(panels = emptyList(), controls = false)
            is RowAction.SearchLanguage -> ui.copy(panels = ui.panels + PanelPage(PanelId.SEARCH_RESULTS))
            // These stay where they are: the change shows beside the panel, or the panel goes on to show it.
            is RowAction.SecondSubtitle, is RowAction.SubtitleSyncTrack, is RowAction.Offer, RowAction.LineStartsNow, RowAction.KeepOriginalStyle,
            RowAction.ResetAppearance, RowAction.SubtitleRemember, RowAction.SubtitleReset, RowAction.SubtitleRestartPoints,
            -> ui
            RowAction.Phone -> ui.copy(panels = emptyList(), controls = false)
            RowAction.Remember, RowAction.Reset, RowAction.RestartPoints -> ui
            else -> ui.copy(panels = ui.panels.dropLast(1))
        }
        return PlayerStep(next, listOf(PlayerEffect.Activate(action)))
    }

    fun skipLabelRes(kind: String): Int = when (kind.lowercase()) {
        "intro" -> R.string.tv_player_skip_intro
        "recap" -> R.string.tv_player_skip_recap
        "outro" -> R.string.tv_player_skip_outro
        "credits" -> R.string.tv_player_skip_credits
        "preview" -> R.string.tv_player_skip_preview
        else -> R.string.tv_player_skip_section
    }
}
