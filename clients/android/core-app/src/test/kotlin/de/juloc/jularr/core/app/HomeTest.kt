package de.juloc.jularr.core.app

import de.juloc.jularr.core.app.home.HomeCard
import de.juloc.jularr.core.app.home.HomeData
import de.juloc.jularr.core.app.home.HomeFeed
import de.juloc.jularr.core.app.home.HomeLayout
import de.juloc.jularr.core.app.home.HomeRows
import de.juloc.jularr.core.app.home.HomeServerRow
import de.juloc.jularr.core.app.home.HomeSnapshotStore
import de.juloc.jularr.core.app.home.HomeTarget
import de.juloc.jularr.core.app.home.withMarks
import de.juloc.jularr.core.app.media.CardMark
import de.juloc.jularr.core.app.media.ContentFilter
import de.juloc.jularr.core.app.media.Languages
import de.juloc.jularr.core.app.media.TitleFormat
import de.juloc.jularr.core.app.request.Request
import de.juloc.jularr.core.app.request.RequestKind
import de.juloc.jularr.core.app.storage.JsonFiles
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder

class HomeTest {
    @get:Rule
    val folder = TemporaryFolder()

    private fun card(id: Long, format: TitleFormat = TitleFormat.SERIES, inLibrary: Boolean = true) = HomeCard(
        key = "k$id", title = "T$id", imageUrl = null, backdropUrl = null, overview = null, year = 2020, rating = 7.5,
        format = format, inLibrary = inLibrary, target = HomeTarget.Work(id),
    )

    private fun trending(format: TitleFormat, ids: LongRange) =
        HomeFeed("${format.name}:1", format.name, 1, format, ids.map { card(it, format, inLibrary = false) })

    private val layout = HomeLayout(
        listOf("continue", "recent", "discover").map {
            HomeServerRow(it, it, if (it == "discover") "SERIES" else null, if (it == "discover") 1 else null)
        },
    )

    @Test
    fun rowsFollowTheOwnOrderThenTheServers() {
        val data = HomeData(
            layout = layout, continueItems = listOf(card(1)), requested = listOf(card(2, inLibrary = false)),
            library = listOf(card(3)), feeds = listOf(trending(TitleFormat.SERIES, 10L..15L)),
        )
        assertEquals(
            listOf("continue", "requested", "top-ten", "recent", "discover:SERIES:1"),
            HomeRows.build(data, ContentFilter.ALL).map { it.key },
        )
    }

    @Test
    fun emptyRowsAreHidden() {
        val data = HomeData(layout = layout, library = listOf(card(3)))
        assertEquals(listOf("recent"), HomeRows.build(data, ContentFilter.ALL).map { it.key })
        assertEquals(emptyList<String>(), HomeRows.build(data, ContentFilter.MOVIES).map { it.key })
        assertEquals(emptyList<String>(), HomeRows.build(HomeData(), ContentFilter.ALL).map { it.key })
    }

    @Test
    fun cardsGetTheirMarkAndARequestedTitleShowsItEverywhere() {
        val request = Request(5, RequestKind.Downloading, percent = 42)
        val data = HomeData(
            library = listOf(card(1).copy(audioLanguages = listOf("ger"))),
            feeds = listOf(HomeFeed("s:1", "s", 1, TitleFormat.SERIES, listOf(card(1), card(2, inLibrary = false)))),
            requested = listOf(card(2, inLibrary = false).copy(request = request, mark = CardMark.Downloading(42))),
            languages = Languages("de", "de"),
        ).withMarks()
        assertEquals(CardMark.Audio("de"), data.library.single().mark)
        assertEquals(CardMark.Audio("de"), data.feeds.single().cards[0].mark)
        assertEquals(CardMark.Downloading(42), data.feeds.single().cards[1].mark)
    }

    @Test
    fun theSnapshotBelongsToOneAccount() {
        val store = HomeSnapshotStore(JsonFiles(folder.newFolder()))
        val data = HomeData(
            layout = layout, library = listOf(card(1)),
            continueItems = listOf(card(2).copy(target = HomeTarget.Resume(2, 9), progress = 0.5f)),
            feeds = listOf(trending(TitleFormat.MOVIE, 5L..6L)), languages = Languages("de", "en"),
        )
        store.write("a", data)
        assertEquals(data, store.read("a"))
        assertNull(store.read("b"))
        store.write("b", data)
        store.delete("a")
        assertNull(store.read("a"))
        assertEquals(data, store.read("b"))
    }
}
