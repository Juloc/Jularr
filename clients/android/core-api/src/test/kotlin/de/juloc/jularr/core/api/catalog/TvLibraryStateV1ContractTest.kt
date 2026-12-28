package de.juloc.jularr.core.api.catalog

import com.sun.net.httpserver.HttpServer
import de.juloc.jularr.core.api.DeviceTokenStore
import kotlinx.coroutines.runBlocking
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test
import java.net.InetSocketAddress

class TvLibraryStateV1ContractTest {
    @Test
    fun asksWithOneParameterPerTitleAndReadsAnOlderServer() {
        val calls = mutableListOf<String>()
        val server = HttpServer.create(InetSocketAddress("127.0.0.1", 0), 0)
        server.createContext("/api/v1") { exchange ->
            synchronized(calls) { calls += exchange.requestURI.toString() }
            val bytes = (
                """[{"id":20,"availabilityStateId":2,"availableUnits":6,"monitoredUnits":12,"isWatchlisted":true},""" +
                    """{"id":30,"availabilityStateId":1,"availableUnits":1,"monitoredUnits":1}]"""
                ).toByteArray()
            exchange.sendResponseHeaders(200, bytes.size.toLong())
            exchange.responseBody.use { it.write(bytes) }
        }
        server.start()
        try {
            val client = HttpTvCatalogV1Client("http://127.0.0.1:${server.address.port}", DeviceTokenStore("token"))
            val states = runBlocking { client.libraryStates(listOf(20, 30)) }
            assertEquals(listOf("/api/v1/library/availability?workIds=20&workIds=30"), calls)
            assertEquals(TvLibraryStateV1(20, 2, 6, 12, true), states[0])
            assertNull(states[1].isWatchlisted)
        } finally {
            server.stop(0)
        }
    }
}
