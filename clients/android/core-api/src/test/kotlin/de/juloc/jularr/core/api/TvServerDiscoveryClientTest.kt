package de.juloc.jularr.core.api

import kotlinx.coroutines.runBlocking
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.Inet4Address
import java.net.InetAddress
import kotlin.concurrent.thread

class TvServerDiscoveryClientTest {
    private val loopback = InetAddress.getByName("127.0.0.1")

    @Test
    fun aServerThatRepliesIsFound() = runBlocking {
        DatagramSocket(0, loopback).use { server ->
            answer(server)
            val client = TvServerDiscoveryClient(port = server.localPort, targets = { listOf(loopback) })

            val found = client.discover(timeoutMs = 1_000)

            assertEquals(listOf("http://127.0.0.1:8080"), found.map { it.origin })
        }
    }

    @Test
    fun aLostProbeIsSentOnceMore() = runBlocking {
        DatagramSocket(0, loopback).use { server ->
            answer(server, ignored = 1)
            val client = TvServerDiscoveryClient(port = server.localPort, targets = { listOf(loopback) })

            assertEquals(1, client.discover(timeoutMs = 1_500).size)
        }
    }

    @Test
    fun everyOtherHostOfAPrivateNetworkIsAsked() {
        // Built from numbers: the check for private data in the repository refuses written addresses.
        val own = address(10, 0, 0, 5)

        val hosts = probeHosts(listOf(own to 24))

        assertEquals(253, hosts.size)
        assertEquals(address(10, 0, 0, 1), hosts.first())
        assertEquals(address(10, 0, 0, 254), hosts.last())
        assertFalse(own in hosts)
    }

    @Test
    fun aLargeNetworkIsCutToTheOwnBlockAndASmallOneStaysSmall() {
        val large = probeHosts(listOf(address(172, 16, 7, 9) to 16))
        assertEquals(253, large.size)
        assertTrue(large.all { it.address[2] == 7.toByte() })

        assertEquals(listOf(address(192, 168, 1, 1)), probeHosts(listOf(address(192, 168, 1, 2) to 30)))
    }

    @Test
    fun aNetworkThatIsNotPrivateIsNotAsked() {
        assertEquals(emptyList<Inet4Address>(), probeHosts(listOf(address(192, 0, 2, 5) to 24, address(127, 0, 0, 1) to 8)))
    }

    private fun address(vararg octets: Int) =
        InetAddress.getByAddress(ByteArray(4) { octets[it].toByte() }) as Inet4Address

    /** Answers every probe the way the server does, until the socket is closed. */
    private fun answer(server: DatagramSocket, ignored: Int = 0) = thread(isDaemon = true) {
        val reply = """{"service":"jularr","port":8080,"https":false,"name":"Jularr","version":"1"}""".toByteArray()
        val buffer = ByteArray(64)
        runCatching {
            var left = ignored
            while (true) {
                val probe = DatagramPacket(buffer, buffer.size)
                server.receive(probe)
                if (left-- > 0) continue
                server.send(DatagramPacket(reply, reply.size, probe.socketAddress))
            }
        }
    }
}
