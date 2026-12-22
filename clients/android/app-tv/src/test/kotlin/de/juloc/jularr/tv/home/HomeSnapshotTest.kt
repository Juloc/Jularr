package de.juloc.jularr.tv.home

import de.juloc.jularr.tv.TvJsonFiles
import de.juloc.jularr.tv.TvLanguages
import de.juloc.jularr.tv.tvAccountKey
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Test
import java.io.File
import java.nio.file.Files

class HomeSnapshotTest {
    private val data = HomeData(
        layout = serverLayout,
        library = listOf(cardOf(1).copy(audioLanguages = listOf("de"), subtitleLanguages = listOf("en", "ja")), cardOf(2, HomeFormat.ANIME_MOVIE)),
        continueItems = listOf(continueCardOf(10).copy(resume = HomeResume("1", "3", 20))),
        feeds = listOf(feedOf("movies", 1, HomeFormat.MOVIE, 100)),
        taste = listOf(tasteOf("anime", HomeFormat.ANIME, 7, 8)),
        languages = TvLanguages("de", "en"),
    )

    private fun folder(): File = Files.createTempDirectory("home-snapshot").toFile()

    @Test
    fun whatIsWrittenComesBackUnchanged() {
        assertEquals(data, HomeSnapshotCodec.decode("key", HomeSnapshotCodec.encode("key", data)))
        val shelves = data.copy(layout = HomeLayout.Shelves(listOf(1, 4)))
        assertEquals(shelves, HomeSnapshotCodec.decode("key", HomeSnapshotCodec.encode("key", shelves)))
    }

    @Test
    fun aCatalogCardKeepsItsSeason() {
        val card = cardOf(5).copy(target = HomeTarget.Work(5, 2))
        val withSeason = data.copy(library = listOf(card))
        assertEquals(withSeason, HomeSnapshotCodec.decode("key", HomeSnapshotCodec.encode("key", withSeason)))
    }

    @Test
    fun noMoreThanTwentyCardsPerKindAreKept() {
        val many = data.copy(
            library = (1L..50L).map { cardOf(it, HomeFormat.SERIES) } + (51L..90L).map { cardOf(it, HomeFormat.MOVIE) },
            continueItems = (1L..30L).map { continueCardOf(it) },
            feeds = listOf(feedOf("movies", 1, HomeFormat.MOVIE, *(1L..30L).toList().toLongArray())),
        )
        val back = HomeSnapshotCodec.decode("key", HomeSnapshotCodec.encode("key", many))!!
        assertEquals(40, back.library.size)
        assertEquals(20, back.library.count { !it.format.isMovie })
        assertEquals(20, back.continueItems.size)
        assertEquals(20, back.feeds.single().cards.size)
    }

    @Test
    fun anotherVersionIsNoSnapshot() {
        val text = HomeSnapshotCodec.encode("key", data).replace("\"version\":3", "\"version\":4")
        assertNull(HomeSnapshotCodec.decode("key", text))
    }

    @Test
    fun aDamagedTextIsNoSnapshot() {
        val text = HomeSnapshotCodec.encode("key", data)
        assertNull(HomeSnapshotCodec.decode("key", text.take(text.length / 2)))
        assertNull(HomeSnapshotCodec.decode("key", "not json"))
        assertNull(HomeSnapshotCodec.decode("key", text.replace("\"format\":\"SERIES\"", "\"format\":\"BOGUS\"")))
        assertNull(HomeSnapshotCodec.decode("key", text.replace("\"title\"", "\"name\"")))
    }

    @Test
    fun anotherAccountsSnapshotIsNotShown() {
        val store = HomeSnapshotStore(TvJsonFiles(folder()))
        val mine = tvAccountKey("https://jularr.example", "slot-1")
        val other = tvAccountKey("https://jularr.example", "slot-2")
        store.write(mine, data)
        assertEquals(data, store.read(mine))
        assertNull(store.read(other))
        assertNull(store.read(tvAccountKey("https://other.example", "slot-1")))
    }

    @Test
    fun aTextCopiedToAnotherAccountsFileIsNotShown() {
        val directory = folder()
        val store = HomeSnapshotStore(TvJsonFiles(directory))
        val mine = tvAccountKey("https://jularr.example", "slot-1")
        val other = tvAccountKey("https://jularr.example", "slot-2")
        store.write(mine, data)
        File(directory, "home-$mine.json").copyTo(File(directory, "home-$other.json"))
        assertNull(store.read(other))
        assertNotNull(store.read(mine))
    }

    @Test
    fun theFileNameSaysNothingAboutServerOrAccount() {
        val key = tvAccountKey("https://jularr.example", "slot-1")
        assertFalse(key.contains("jularr") || key.contains("slot"))
        assertEquals(64, key.length)
    }

    @Test
    fun aDamagedFileIsIgnoredAndDeleteAllRemovesEverything() {
        val directory = folder()
        val store = HomeSnapshotStore(TvJsonFiles(directory))
        val key = tvAccountKey("https://jularr.example", null)
        store.write(key, data)
        File(directory, "home-$key.json").writeText("{")
        assertNull(store.read(key))
        store.write(key, data)
        store.deleteAll()
        assertNull(store.read(key))
        assertEquals(0, directory.list()!!.size)
    }

    @Test
    fun withoutALayoutNothingIsWritten() {
        val directory = folder()
        val store = HomeSnapshotStore(TvJsonFiles(directory))
        store.write("k", HomeData())
        assertEquals(0, directory.list()!!.size)
    }
}
