package de.juloc.jularr.core.api

import de.juloc.jularr.core.model.DiscoveredJularrServer
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.delay
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.json.JSONException
import org.json.JSONObject
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.Inet4Address
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.NetworkInterface
import java.net.SocketException
import java.net.SocketTimeoutException
import java.nio.ByteBuffer

/**
 * Best-effort LAN discovery for #489: sends [ProbeMessage] to [Port] and collects unique
 * replies from Jularr servers for the given time. This is a plain UDP probe/reply protocol, not
 * real mDNS/DNS-SD (`_jularr._tcp.local`).
 * The probe is broadcast and also sent to every host of the device's own private networks, because
 * Docker does not pass a broadcast on to a server in a container. It is sent twice for lost packets.
 * A server that never replies (no server running, firewalled) simply yields an empty list; the
 * caller falls back to manual setup.
 */
class TvServerDiscoveryClient(
    private val port: Int = Port,
    private val targets: () -> List<InetAddress> = ::lanTargets,
) {
    suspend fun discover(timeoutMs: Long = DefaultTimeoutMs): List<DiscoveredJularrServer> =
        withContext(Dispatchers.IO) { runDiscovery(timeoutMs) }

    private suspend fun runDiscovery(timeoutMs: Long): List<DiscoveredJularrServer> {
        val found = LinkedHashMap<String, DiscoveredJularrServer>()

        val socket = try {
            DatagramSocket().apply {
                broadcast = true
                soTimeout = SocketPollMs
                // Room for the probes that wait for an address to answer; a full buffer would hold up the rest.
                sendBufferSize = SendBufferSize
            }
        } catch (exception: SocketException) {
            return emptyList()
        }

        socket.use {
            coroutineScope {
                val deadline = System.currentTimeMillis() + timeoutMs
                val sender = launch { sendProbes(socket) }
                val buffer = ByteArray(MaxReplySize)

                while (System.currentTimeMillis() < deadline) {
                    ensureActive()
                    val packet = DatagramPacket(buffer, buffer.size)
                    try {
                        socket.receive(packet)
                    } catch (timeout: SocketTimeoutException) {
                        continue
                    } catch (closed: SocketException) {
                        break
                    }

                    val server = parseReply(packet) ?: continue
                    found[server.origin] = server
                }

                sender.cancel()
            }
        }

        return found.values.toList()
    }

    private suspend fun sendProbes(socket: DatagramSocket) = coroutineScope {
        val probe = ProbeMessage.toByteArray()
        val destinations = targets()
        repeat(ProbeRounds) { round ->
            if (round > 0) {
                delay(RepeatAfterMs)
            }
            for (destination in destinations) {
                ensureActive()
                // One address that cannot be reached must not keep the others from being asked.
                runCatching {
                    socket.send(DatagramPacket(probe, probe.size, destination, port))
                }
            }
        }
    }

    private fun parseReply(packet: DatagramPacket): DiscoveredJularrServer? {
        val json = try {
            JSONObject(String(packet.data, packet.offset, packet.length, Charsets.UTF_8))
        } catch (exception: JSONException) {
            return null
        }

        if (json.optString("service") != "jularr") {
            return null
        }

        val host = (packet.socketAddress as? InetSocketAddress)?.address?.hostAddress
            ?: return null
        val port = json.optInt("port", -1)
        if (port <= 0) {
            return null
        }

        val scheme = if (json.optBoolean("https", false)) "https" else "http"
        return DiscoveredJularrServer(
            origin = "$scheme://$host:$port",
            name = json.optString("name", "Jularr"),
            version = json.optString("version", ""),
        )
    }

    private companion object {
        const val Port = 37812
        const val ProbeMessage = "JULARR_DISCOVER_V1"
        const val BroadcastAddress = "255.255.255.255"
        const val MaxReplySize = 2048
        const val SocketPollMs = 300
        const val DefaultTimeoutMs = 2_000L
        const val ProbeRounds = 2
        const val RepeatAfterMs = 700L
        const val SendBufferSize = 512 * 1024

        fun lanTargets(): List<InetAddress> =
            listOf(InetAddress.getByName(BroadcastAddress)) + probeHosts(localNetworks())

        /** The IPv4 addresses, with their prefix length, of the interfaces that lead to a local network. */
        fun localNetworks(): List<Pair<Inet4Address, Int>> = runCatching {
            NetworkInterface.getNetworkInterfaces().asSequence()
                .filter { it.isUp && !it.isLoopback && !it.isPointToPoint }
                .flatMap { it.interfaceAddresses.asSequence() }
                .mapNotNull { entry -> (entry.address as? Inet4Address)?.let { it to entry.networkPrefixLength.toInt() } }
                .toList()
        }.getOrDefault(emptyList())
    }
}

/**
 * Every other host of the private networks among [networks] (address and prefix length).
 * A network larger than /24 counts as the /24 the address is in.
 */
internal fun probeHosts(networks: List<Pair<Inet4Address, Int>>): List<Inet4Address> =
    networks.filter { (own, _) -> own.isSiteLocalAddress }
        .flatMap { (own, prefix) ->
            val address = ByteBuffer.wrap(own.address).int
            val hostBits = -1 ushr prefix.coerceIn(24, 31)
            val first = address and hostBits.inv()
            (first + 1 until (first or hostBits))
                .filter { it != address }
                .map { InetAddress.getByAddress(ByteBuffer.allocate(4).putInt(it).array()) as Inet4Address }
        }
        .distinct()
