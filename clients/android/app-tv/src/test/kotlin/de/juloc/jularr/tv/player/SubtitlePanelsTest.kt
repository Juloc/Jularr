package de.juloc.jularr.tv.player

import de.juloc.jularr.core.api.playbackextras.TvV1PlaybackTrack
import de.juloc.jularr.core.api.playbackextras.TvV1SubtitleOffer
import de.juloc.jularr.tv.subtitles.SearchStatus
import de.juloc.jularr.tv.subtitles.SubtitleSearch
import de.juloc.jularr.tv.subtitles.SubtitleServer
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import java.util.Locale

class SubtitlePanelsTest {
    private val tracks = listOf(
        TvV1PlaybackTrack("s2", 3, "de", null, null, false, false, true, true),
        TvV1PlaybackTrack("s3", 3, "en", null, null, false, false, true, false),
        TvV1PlaybackTrack("s4", 3, "ja", null, null, false, false, false, false, isPicture = true),
    )
    private val all = SubtitleServer(canSearch = true, canRemember = true, keepsChoice = true)
    private val data = PanelData(subtitles = SubtitlePanelData(tracks = tracks, first = "s2", server = all))

    private fun rows(panel: PanelId, data: PanelData = this.data) = PlayerPanels.rows(panel, data, Locale.GERMAN)
    private fun actions(panel: PanelId, data: PanelData = this.data) = rows(panel, data).map { it.action }

    private fun press(panel: PanelId, action: RowAction, data: PanelData = this.data): PlayerStep {
        val rows = rows(panel, data)
        val ui = PlayerUi(controls = true, panels = listOf(PanelPage(panel, rows.indexOfFirst { it.action == action })))
        return PlayerLogic.key(ui, PlayerKey.OK, PlayerContext(rows = rows))
    }

    @Test fun theListHasTheTracksAndBelowThemTheRest() {
        assertEquals(
            listOf(
                RowAction.Subtitle(null), RowAction.Subtitle("s2"), RowAction.Subtitle("s3"), RowAction.Subtitle("s4"),
                RowAction.Open(PanelId.SECOND), RowAction.Open(PanelId.SUBTITLE_SYNC), RowAction.Open(PanelId.APPEARANCE),
                RowAction.Open(PanelId.SEARCH),
            ),
            actions(PanelId.SUBTITLES),
        )
        val off = PanelData(subtitles = SubtitlePanelData(tracks = tracks))
        assertEquals(RowAction.Open(PanelId.APPEARANCE), actions(PanelId.SUBTITLES, off)[4])
        assertEquals(5, actions(PanelId.SUBTITLES, off).size)
    }

    @Test fun tracksWithBibliographicCodesAreNamedAndTheWantedLanguageComesFirst() {
        fun track(key: String, type: Int, language: String, title: String? = null) =
            TvV1PlaybackTrack(key, type, language, title, null, false, false, true, false)
        val subtitles = listOf(track("s2", 3, "eng"), track("s3", 3, "cze"), track("s4", 3, "ger", "Signs"), track("s5", 3, "ger", "Full"))
        val audio = listOf(track("s6", 2, "jpn"), track("s7", 2, "eng"), track("s8", 2, "ger"))
        val file = PanelData(tracks = audio, wantedAudio = "ja", wantedSubtitle = "cs", subtitles = SubtitlePanelData(tracks = subtitles, first = "s4"))

        // Off stays on top; the wanted language, then the app's, then the file's order.
        val listed = rows(PanelId.SUBTITLES, file).take(5)
        assertEquals(listOf(null, "s3", "s4", "s5", "s2"), listed.map { (it.action as RowAction.Subtitle).key })
        assertEquals(listOf("Tschechisch", "Deutsch", "Deutsch", "Englisch"), listed.drop(1).map { (it.label as PlayerText.Plain).value })
        assertEquals(listOf("Signs", "Full"), listed.subList(2, 4).map { (it.value as PlayerText.Plain).value })
        assertEquals(listOf("s3", "s5", "s2"), actions(PanelId.SECOND, file).filterIsInstance<RowAction.SecondSubtitle>().mapNotNull { it.key })
        assertEquals(listOf("s6", "s8", "s7"), actions(PanelId.AUDIO, file).filterIsInstance<RowAction.Audio>().map { it.key })
    }

    @Test fun whatAnOlderServerCannotDoIsNotOffered() {
        val old = PanelData(subtitles = SubtitlePanelData(tracks = tracks, first = "s2"))
        assertFalse(RowAction.Open(PanelId.SEARCH) in actions(PanelId.SUBTITLES, old))
        assertFalse(RowAction.SubtitleRemember in actions(PanelId.SUBTITLE_SYNC, old))
        assertTrue(RowAction.SubtitleShift in actions(PanelId.SUBTITLE_SYNC, old))
    }

    @Test fun theSecondSubtitleIsAnotherTextTrackAndItsPanelStaysOpen() {
        assertEquals(listOf(null, "s3"), actions(PanelId.SECOND).filterIsInstance<RowAction.SecondSubtitle>().map { it.key })
        val step = press(PanelId.SECOND, RowAction.SecondSubtitle("s3"))
        assertEquals(PanelId.SECOND, step.ui.panel?.id)
        assertEquals(listOf(PlayerEffect.Activate(RowAction.SecondSubtitle("s3"))), step.effects)
    }

    @Test fun lineStartsNowStaysAndTheFirstPointClosesThePanel() {
        assertEquals(PanelId.SUBTITLE_SYNC, press(PanelId.SUBTITLE_SYNC, RowAction.LineStartsNow).ui.panel?.id)
        val marked = press(PanelId.SUBTITLE_TWO_POINT, RowAction.SubtitleMarkPoint).ui
        assertTrue(marked.panels.isEmpty() && !marked.controls)
    }

    @Test fun appearanceValuesChangeWithLeftAndRight() {
        val rows = rows(PanelId.APPEARANCE)
        val ui = PlayerUi(controls = true, panels = listOf(PanelPage(PanelId.APPEARANCE)))
        val step = PlayerLogic.key(ui, PlayerKey.RIGHT, PlayerContext(rows = rows))
        assertEquals(listOf(PlayerEffect.Adjust(rows.first().action, 1, 0)), step.effects)
        // The ticked "keep original style" is a switch, so the panel opens on its first value.
        assertEquals(0, PlayerLogic.panelRow(PanelPage(PanelId.APPEARANCE), rows))
    }

    @Test fun aLanguageOpensTheOffersAndTheyStayWhileOneLoads() {
        val step = press(PanelId.SEARCH, RowAction.SearchLanguage("en"))
        assertEquals(listOf(PanelId.SEARCH, PanelId.SEARCH_RESULTS), step.ui.panels.map { it.id })
        val offer = TvV1SubtitleOffer("a1", "OpenSubtitles", "en", "Film.2020.1080p", false, 12)
        val found = PanelData(subtitles = data.subtitles.copy(search = SubtitleSearch(SearchStatus.DONE, listOf(offer))))
        assertEquals(PanelId.SEARCH_RESULTS, press(PanelId.SEARCH_RESULTS, RowAction.Offer("a1"), found).ui.panel?.id)
        // A line that only says something does nothing.
        val empty = PanelData(subtitles = data.subtitles.copy(search = SubtitleSearch(SearchStatus.RUNNING)))
        assertTrue(press(PanelId.SEARCH_RESULTS, rows(PanelId.SEARCH_RESULTS, empty).single().action, empty).effects.isEmpty())
    }

    @Test fun withTwoSubtitlesThePanelChoosesTheMovedOneInPillsAndStillOpensOnShift() {
        val two = PanelData(subtitles = data.subtitles.copy(second = "s3"))
        assertEquals(listOf(RowAction.SubtitleSyncTrack(0), RowAction.SubtitleSyncTrack(1)), actions(PanelId.SUBTITLE_SYNC, two).take(2))
        assertFalse(actions(PanelId.SUBTITLE_SYNC).any { it is RowAction.SubtitleSyncTrack })

        val rows = rows(PanelId.SUBTITLE_SYNC, two)
        assertEquals(2, PlayerLogic.panelRow(PanelPage(PanelId.SUBTITLE_SYNC), rows))
        fun key(at: Int, key: PlayerKey): PlayerStep {
            val ui = PlayerUi(controls = true, panels = listOf(PanelPage(PanelId.SUBTITLE_SYNC, at)))
            return PlayerLogic.key(ui, key, PlayerContext(rows = rows))
        }
        assertEquals(0, key(2, PlayerKey.UP).ui.panel?.row)
        assertEquals(1, key(0, PlayerKey.RIGHT).ui.panel?.row)
        assertEquals(2, key(1, PlayerKey.DOWN).ui.panel?.row)
        val chosen = key(1, PlayerKey.OK)
        assertEquals(PanelId.SUBTITLE_SYNC, chosen.ui.panel?.id)
        assertEquals(listOf(PlayerEffect.Activate(RowAction.SubtitleSyncTrack(1))), chosen.effects)
    }
}
