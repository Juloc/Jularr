package de.juloc.jularr.tv.player

import de.juloc.jularr.core.model.ClientMediaSegment
import de.juloc.jularr.tv.R
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class PlayerLogicTest {
    private val film = PlayerContext(positionMs = 100_000, durationMs = 1_000_000, chapterStarts = listOf(0, 90_000, 500_000))

    private fun PlayerUi.press(key: PlayerKey, context: PlayerContext = film, repeat: Int = 0) =
        PlayerLogic.key(this, key, context, repeat)

    @Test fun seekStepsFollowTheDirectionGrowWhileHeldAndStayInTheVideo() {
        fun to(from: Long, direction: Int, repeat: Int = 0) = PlayerLogic.seekTarget(from, direction, repeat, 600_000, 10_000, 30_000)
        assertEquals(90_000, to(100_000, -1))
        assertEquals(130_000, to(100_000, 1))
        assertEquals(190_000, to(100_000, 1, repeat = 4))
        assertEquals(280_000, to(100_000, 1, repeat = 12))
        assertEquals(0, to(5_000, -1))
        assertEquals(600_000, to(590_000, 1))
    }

    @Test fun chapterLookupFindsTheRunningChapter() {
        val starts = listOf(0L, 90_000, 500_000)
        assertEquals(0, PlayerLogic.chapterAt(starts, 0))
        assertEquals(1, PlayerLogic.chapterAt(starts, 90_000))
        assertEquals(1, PlayerLogic.chapterAt(starts, 499_999))
        assertEquals(2, PlayerLogic.chapterAt(starts, 900_000))
        assertEquals(0, PlayerLogic.chapterAt(listOf(5_000L), 0))
        assertEquals(0, PlayerLogic.chapterAt(emptyList(), 10))
    }

    @Test fun aCountedChapterHasNoNameOfItsOwn() {
        for (title in listOf(null, "", " ", "Chapter 1", "chapter 12", "Kapitel 3", "04")) assertNull(title, PlayerLogic.ownChapterTitle(title))
        for (title in listOf("Opening", "Chapter One")) assertEquals(title, PlayerLogic.ownChapterTitle(title))
    }

    @Test fun backClosesPanelThenRowThenControlsThenLeaves() {
        var ui = PlayerUi(controls = true, panels = listOf(PanelPage(PanelId.AUDIO), PanelPage(PanelId.SYNC)), chapter = 1, previewMs = 5)
        ui = PlayerLogic.back(ui).ui
        assertEquals(listOf(PanelId.AUDIO), ui.panels.map { it.id })
        ui = PlayerLogic.back(ui).ui
        assertTrue(ui.panels.isEmpty())
        ui = PlayerLogic.back(ui).ui
        assertNull(ui.chapter)
        ui = PlayerLogic.back(ui).ui
        assertNull(ui.previewMs)
        assertTrue(ui.controls)
        ui = PlayerLogic.back(ui).ui
        assertFalse(ui.controls)
        assertEquals(listOf(PlayerEffect.Exit), PlayerLogic.back(ui).effects)
    }

    @Test fun backOnTheEndCardWatchesTheCreditsAndLeavesOnceTheVideoIsOver() {
        val card = PlayerUi(endCard = EndCardButton.PLAY_NEXT)
        val watching = PlayerLogic.back(card).ui
        assertNull(watching.endCard)
        assertTrue(watching.creditsWatched)
        assertEquals(listOf(PlayerEffect.Exit), PlayerLogic.back(card, ended = true).effects)
    }

    @Test fun anyKeyShowsTheControlsOnTheBarAndArrowsAlreadySeek() {
        val shown = PlayerUi().press(PlayerKey.DOWN)
        assertTrue(shown.ui.controls)
        assertEquals(PlayerFocus.BAR, shown.ui.focus)
        val seeking = PlayerUi().press(PlayerKey.RIGHT)
        assertEquals(130_000L, seeking.ui.previewMs)
        assertTrue(seeking.effects.isEmpty())
        assertEquals(listOf(PlayerEffect.SeekTo(130_000)), seeking.ui.press(PlayerKey.OK).effects)
    }

    @Test fun okSkipsWhileTheControlsAreHidden() {
        val step = PlayerUi().press(PlayerKey.OK, film.copy(skipVisible = true))
        assertEquals(listOf(PlayerEffect.SkipSegment), step.effects)
    }

    @Test fun downGoesToTheButtonsAndTheRowHoldsOnlyWhatTheVideoHas() {
        val context = film.copy(hasNext = true)
        var ui = PlayerUi(controls = true).press(PlayerKey.DOWN, context).ui
        assertEquals(PlayerFocus.PLAY, ui.focus)
        ui = ui.press(PlayerKey.LEFT, context).ui
        assertEquals(PlayerFocus.PLAY, ui.focus)
        val order = generateSequence(ui) { it.press(PlayerKey.RIGHT, context).ui }.take(5).map { it.focus }.toList()
        assertEquals(
            listOf(PlayerFocus.PLAY, PlayerFocus.NEXT, PlayerFocus.AUDIO, PlayerFocus.SUBTITLES, PlayerFocus.SETTINGS),
            order,
        )
    }

    @Test fun downFromTheButtonsOpensTheRowOnTheRunningChapterAndOkSeeksThere() {
        val open = PlayerUi(controls = true, focus = PlayerFocus.AUDIO).press(PlayerKey.DOWN).ui
        assertEquals(1, open.chapter)
        val closed = open.press(PlayerKey.UP).ui
        assertNull(closed.chapter)
        assertEquals(PlayerFocus.AUDIO, closed.focus)
        val step = open.press(PlayerKey.RIGHT).ui.press(PlayerKey.OK)
        assertEquals(listOf(PlayerEffect.SeekTo(500_000)), step.effects)
        assertNull(step.ui.chapter)
    }

    @Test fun downFromTheButtonsDoesNothingWithoutChapters() {
        val ui = PlayerUi(controls = true, focus = PlayerFocus.PLAY)
        assertEquals(ui, ui.press(PlayerKey.DOWN, film.copy(chapterStarts = emptyList())).ui)
    }

    @Test fun aSubListStacksOnItsPanelAndATrackClosesIt() {
        val rows = PlayerPanels.rows(PanelId.AUDIO, PanelData())
        val context = film.copy(rows = rows)
        val panel = PlayerUi(controls = true, panels = listOf(PanelPage(PanelId.AUDIO, 0))).press(PlayerKey.OK, context)
        assertEquals(listOf(PanelId.AUDIO, PanelId.SYNC), panel.ui.panels.map { it.id })
        val track = listOf(PanelRow(RowAction.Audio("s1"), PlayerText.Plain("Deutsch")))
        val chosen = panel.ui.copy(panels = listOf(PanelPage(PanelId.AUDIO))).press(PlayerKey.OK, film.copy(rows = track))
        assertTrue(chosen.ui.panels.isEmpty())
        assertEquals(listOf(PlayerEffect.Activate(RowAction.Audio("s1"))), chosen.effects)
    }

    @Test fun arrowsChangeAStepperRowOnly() {
        val rows = PlayerPanels.rows(PanelId.SYNC, PanelData())
        val ui = PlayerUi(panels = listOf(PanelPage(PanelId.SYNC, 0)))
        assertEquals(listOf(PlayerEffect.Adjust(RowAction.Offset, 1, 0)), ui.press(PlayerKey.RIGHT, film.copy(rows = rows)).effects)
        assertTrue(ui.press(PlayerKey.DOWN, film.copy(rows = rows)).ui.press(PlayerKey.RIGHT, film.copy(rows = rows)).effects.isEmpty())
    }

    @Test fun controlsStayWhileSomethingIsOpenOrPaused() {
        val ui = PlayerUi(controls = true)
        assertFalse(PlayerLogic.autoHide(ui, isPlaying = true).controls)
        assertTrue(PlayerLogic.autoHide(ui, isPlaying = false).controls)
        assertTrue(PlayerLogic.autoHide(ui.copy(previewMs = 1), isPlaying = true).controls)
        assertTrue(PlayerLogic.autoHide(ui.copy(chapter = 0), isPlaying = true).controls)
    }

    @Test fun theEndCardShowsFromTheCreditsOnUnlessTheViewerWatchesThem() {
        fun due(ended: Boolean, position: Long, watched: Boolean = false, next: Boolean = true, credits: Long? = 900) =
            PlayerLogic.endCardDue(next, ended, credits, position, watched)
        assertFalse(due(ended = false, position = 899))
        assertTrue(due(ended = false, position = 900))
        assertFalse(due(ended = false, position = 950, watched = true))
        assertTrue(due(ended = true, position = 1000, watched = true))
        assertFalse(due(ended = false, position = 999, credits = null))
        assertFalse(due(ended = true, position = 1000, next = false))
    }

    @Test fun theServersSoundTrackIsTheAudioGroupAtTheSamePlace() {
        val keys = listOf("s1", "s2", "s10")
        assertEquals(1, PlayerLogic.audioGroup(keys, "s2", 3))
        assertEquals(2, PlayerLogic.audioGroup(listOf("s10", "s1", "s2"), "s10", 3))
        assertNull(PlayerLogic.audioGroup(keys, "s2", 1))
        assertNull(PlayerLogic.audioGroup(keys, "s2", 2))
        assertNull(PlayerLogic.audioGroup(keys, "s7", 3))
        assertNull(PlayerLogic.audioGroup(keys, null, 3))
    }

    @Test fun skipSegmentsFollowTheirWindowsAndLabels() {
        val windows = listOf(
            ClientMediaSegment("intro", 0, 90_000, canSkip = true),
            ClientMediaSegment("recap", 100_000, 120_000, canSkip = true),
            ClientMediaSegment("preview", 200_000, 210_000, canSkip = false),
        )
        assertEquals("intro", PlayerLogic.activeSkipSegment(windows, 0)?.kind)
        assertNull(PlayerLogic.activeSkipSegment(windows, 90_000))
        assertEquals("recap", PlayerLogic.activeSkipSegment(windows, 100_000)?.kind)
        assertNull(PlayerLogic.activeSkipSegment(windows, 205_000))
        assertEquals(R.string.tv_player_skip_intro, PlayerLogic.skipLabelRes("intro"))
        assertEquals(R.string.tv_player_skip_recap, PlayerLogic.skipLabelRes("Recap"))
    }
}
