package de.juloc.jularr.tv.remote

import de.juloc.jularr.core.api.AppApiException
import de.juloc.jularr.core.api.playback.TvLaunchV1
import de.juloc.jularr.core.api.playback.TvRemoteCommandV1
import de.juloc.jularr.core.api.playback.TvRemoteNextV1
import de.juloc.jularr.core.api.playback.TvRemoteStateV1
import de.juloc.jularr.core.api.playback.TvRemoteV1Client
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.awaitCancellation
import kotlinx.coroutines.cancelAndJoin
import kotlinx.coroutines.launch
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withTimeout
import org.junit.Assert.assertEquals
import org.junit.Test

class RemoteLinkTest {
    /** Time passes only in pauses, so the waits of the link can be read off. */
    private var time = 0L
    private val pauses = mutableListOf<Long>()
    private val commands = mutableListOf<String>()
    private val launched = mutableListOf<TvLaunchV1>()
    private var refused = 0
    private var oldAsks = 0

    /** Each step answers one call; after the last one the script is done and the call waits. */
    private class Remote(vararg steps: () -> TvRemoteNextV1) : TvRemoteV1Client {
        private val open = ArrayDeque(steps.toList())
        val done = CompletableDeferred<Unit>()
        var calls = 0

        override suspend fun next(isAllowed: Boolean, waitSeconds: Int): TvRemoteNextV1 {
            calls++
            val step = open.removeFirstOrNull() ?: run {
                done.complete(Unit)
                awaitCancellation()
            }
            return step()
        }

        override suspend fun report(state: TvRemoteStateV1) = Unit
    }

    private fun failure(status: Int): () -> TvRemoteNextV1 = { throw AppApiException(status, "x", "x", null, "x") }
    private fun answer(vararg types: String, launch: TvLaunchV1? = null): () -> TvRemoteNextV1 =
        { TvRemoteNextV1(types.mapIndexed { index, type -> TvRemoteCommandV1("$index", type) }, launch) }

    private fun link(remote: TvRemoteV1Client, old: suspend () -> TvLaunchV1? = { null }) = RemoteLink(
        remote,
        oldLaunch = old,
        onCommand = { commands += it.type },
        onLaunch = { launched += it },
        onUnauthorized = { refused++ },
        now = { time },
        pause = {
            pauses += it
            time += it
        },
    )

    private fun play(remote: Remote, isAllowed: Boolean = true) = runBlocking {
        withTimeout(5_000) {
            val job = launch { link(remote).run(isAllowed) }
            remote.done.await()
            job.cancelAndJoin()
        }
    }

    @Test fun handsOverCommandsInOrderAndTheLaunch() {
        play(Remote(answer("play", "pause", "next", launch = TvLaunchV1("l", 4))))
        assertEquals(listOf("play", "pause", "next"), commands)
        assertEquals(listOf(TvLaunchV1("l", 4)), launched)
    }

    @Test fun switchedOffDropsCommandsButKeepsTheLaunch() {
        play(Remote(answer("play", launch = TvLaunchV1("l", 4))), isAllowed = false)
        assertEquals(emptyList<String>(), commands)
        assertEquals(1, launched.size)
    }

    @Test fun errorsBackOffUpToThirtySecondsAndASuccessStartsOver() {
        val down = failure(503)
        play(Remote(down, down, down, down, down, down, down, answer("play", launch = TvLaunchV1("l", 1)), down))
        assertEquals(listOf(1_000L, 2_000L, 4_000L, 8_000L, 16_000L, 30_000L, 30_000L), pauses.take(7))
        assertEquals(1_000L, pauses.last())
    }

    @Test fun anOlderServerIsAskedForLaunchesEveryFourSeconds() = runBlocking {
        val remote = Remote(failure(404))
        val asked = CompletableDeferred<Unit>()
        withTimeout(5_000) {
            val job = launch {
                link(remote, old = {
                    if (++oldAsks == 3) {
                        asked.complete(Unit)
                        awaitCancellation()
                    }
                    TvLaunchV1("o", 7).takeIf { oldAsks == 1 }
                }).run(true)
            }
            asked.await()
            job.cancelAndJoin()
        }
        assertEquals(1, remote.calls)
        assertEquals(listOf(4_000L, 4_000L), pauses)
        assertEquals(listOf(TvLaunchV1("o", 7)), launched)
    }

    @Test fun aRefusedDeviceSignsOutAndStops() = runBlocking {
        withTimeout(5_000) { link(Remote(failure(401))).run(true) }
        assertEquals(1, refused)
        assertEquals(emptyList<Long>(), pauses)
    }
}
