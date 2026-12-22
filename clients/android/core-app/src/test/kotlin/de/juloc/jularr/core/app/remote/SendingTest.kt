package de.juloc.jularr.core.app.remote

import de.juloc.jularr.core.api.AppApiException
import de.juloc.jularr.core.api.remote.RemoteCommandV1
import de.juloc.jularr.core.app.until
import kotlinx.coroutines.delay
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.yield
import org.junit.Assert.assertEquals
import org.junit.Test
import java.io.IOException

class SendingTest {
    private fun command(id: String, type: String = "key", text: String? = null) = RemoteCommandV1(id, type, text = text)

    @Test fun commandsKeepOrderAndARetryKeepsItsId() = runBlocking {
        val sent = mutableListOf<String>()
        var fail = true
        val queue = CommandQueue(this, { 0 }, { _, c ->
            sent += c.id
            if (fail) { fail = false; throw IOException() }
        }, { _, _ -> })
        queue.offer("tv", command("1"))
        queue.offer("tv", command("2"))
        until { sent.size > 2 }
        assertEquals(listOf("1", "1", "2"), sent)
    }

    @Test fun oldPressesAreDroppedAndRefusalsReported() = runBlocking {
        var time = 0L
        val sent = mutableListOf<String>()
        val failed = mutableListOf<String?>()
        val queue = CommandQueue(this, { time }, { _, c ->
            sent += c.id
            delay(50)
            time += 4_000
            throw AppApiException(409, TV_CLOSED_CODE, "", null, "")
        }, { _, code -> failed += code })
        queue.offer("tv", command("1"))
        queue.offer("tv", command("2"))
        until { failed.size > 1 }
        assertEquals(listOf("1"), sent)
        assertEquals(listOf(TV_CLOSED_CODE, null), failed)
    }

    @Test fun onlyTheNewestWaitingTextIsSent() = runBlocking {
        val sent = mutableListOf<String?>()
        val queue = CommandQueue(this, { 0 }, { _, c -> delay(50); sent += c.text ?: c.type }, { _, _ -> })
        queue.offer("tv", command("0"))
        yield()
        queue.offer("tv", command("1", "text", "a"))
        queue.offer("tv", command("2", "text", "ab"))
        queue.offer("tv", command("3", "submitText"))
        until { sent.size > 2 }
        assertEquals(listOf<String?>("key", "ab", "submitText"), sent)
    }

    @Test fun typingSendsTheFirstAtOnceThenTheNewest() = runBlocking {
        var time = 0L
        val sent = mutableListOf<String>()
        val throttle = TextThrottle(this, { time }, 100) { sent += it }
        throttle.typed("a")
        throttle.typed("ab")
        throttle.typed("abc")
        assertEquals(listOf("a"), sent)
        until { sent.size > 1 }
        assertEquals(listOf("a", "abc"), sent)
        time = 100
        throttle.typed("abcd")
        throttle.typed("abcde")
        throttle.flush()
        assertEquals(listOf("a", "abc", "abcd", "abcde"), sent)
    }
}
