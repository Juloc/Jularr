package de.juloc.jularr.tv

import de.juloc.jularr.core.model.InstanceCapabilities
import kotlinx.coroutines.runBlocking
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Test
import java.io.File
import org.json.JSONException
import java.io.IOException
import java.nio.file.Files

class TvCapabilitiesStoreTest {
    private val stored = InstanceCapabilities(listOf("profile.media.read"), listOf("Library"))
    private val key = tvAccountKey("https://jularr.example", "slot-1")
    private val directory: File = Files.createTempDirectory("capabilities").toFile()
    private val store = TvCapabilitiesStore(TvJsonFiles(directory))

    @Test
    fun storedCapabilitiesComeBack() {
        store.write(key, stored)
        assertEquals(stored, store.read(key))
        assertFalse(File(directory, "capabilities-$key.json").readText().contains("Bearer"))
    }

    @Test
    fun nothingStoredIsNull() {
        assertNull(store.read(key))
    }

    @Test
    fun aDamagedFileAnotherVersionOrAnotherAccountIsNull() {
        store.write(key, stored)
        val file = File(directory, "capabilities-$key.json")
        val text = file.readText()
        file.writeText(text.take(text.length / 2))
        assertNull(store.read(key))
        file.writeText(text.replace("\"version\":1", "\"version\":2"))
        assertNull(store.read(key))
        file.writeText(text)
        assertNull(store.read(tvAccountKey("https://jularr.example", "slot-2")))
    }

    @Test
    fun deleteAllRemovesThem() {
        store.write(key, stored)
        store.deleteAll()
        assertNull(store.read(key))
    }

    @Test
    fun equalCapabilitiesChangeNothing() = runBlocking {
        assertEquals(TvCapabilitiesRefresh.Unchanged, refreshCapabilities(stored) { stored.copy() })
    }

    @Test
    fun changedCapabilitiesReplaceTheOldOnes() = runBlocking {
        val changed = stored.copy(modules = listOf("Library", "Playback"))
        assertEquals(TvCapabilitiesRefresh.Changed(changed), refreshCapabilities(stored) { changed })
    }

    @Test
    fun aRevokedDeviceIsExpired() = runBlocking {
        assertEquals(TvCapabilitiesRefresh.Expired, refreshCapabilities(stored) { null })
    }

    @Test
    fun anUnreachableServerLeavesEverythingAsItIs() = runBlocking {
        assertEquals(TvCapabilitiesRefresh.Unreachable, refreshCapabilities(stored) { throw IOException("offline") })
    }

    @Test
    fun anUnreadableAnswerLeavesEverythingAsItIs() = runBlocking {
        assertEquals(TvCapabilitiesRefresh.Unreachable, refreshCapabilities(stored) { throw JSONException("not JSON") })
    }
}
