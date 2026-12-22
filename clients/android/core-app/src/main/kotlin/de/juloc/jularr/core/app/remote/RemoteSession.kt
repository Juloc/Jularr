package de.juloc.jularr.core.app.remote

import de.juloc.jularr.core.api.remote.RemoteCommandV1
import de.juloc.jularr.core.api.remote.RemoteStateV1
import de.juloc.jularr.core.api.remote.RemoteTvV1

const val TV_CLOSED_CODE = "remote_tv_closed"
const val TV_NOT_ALLOWED_CODE = "remote_tv_not_allowed"

/** Everything the phone knows about the account's TVs. Every change makes a new one. */
data class RemoteSession(
    /** False for a server that has no remote: then nothing of it is shown. */
    val supported: Boolean = true,
    val tvs: List<RemoteTvV1> = emptyList(),
    /** The TV last chosen or steered; while the remote is open it is the one shown there. */
    val lastSteeredId: String? = null,
    val pageOpen: Boolean = false,
    /** What the TV said last. */
    val reported: TimedState? = null,
    /** [reported] with the commands sent since, so a press shows at once. */
    val shown: TimedState? = null,
    /** The last question about the state went unanswered. */
    val connectionLost: Boolean = false,
    /** The TV the last command found closed. */
    val closedTvId: String? = null,
) {
    /** The one TV whose state is asked for. */
    val followedId: String?
        get() = if (pageOpen) lastSteeredId else barTv(tvs, lastSteeredId)?.id

    val followed: RemoteTvV1? get() = tvs.firstOrNull { it.id == followedId }

    /** The state of the followed TV; null until it said something. */
    val playback: TimedState? get() = shown?.takeIf { it.tvId == followedId }

    /** The TV the bar stands for, once its state says its player is on. */
    val bar: RemoteTvV1?
        get() = followed?.takeIf { !pageOpen && playback?.state?.onPlayer == true }

    /** The followed TV cannot be steered at the moment. */
    val unreachable: Boolean
        get() = connectionLost || (followedId != null && (closedTvId == followedId || followed?.isOpen == false))

    /** Why the followed TV takes no commands, as far as known: switched off there, closed or not answering. */
    val blocked: Boolean get() = unreachable || followed?.isAllowed == false

    /** Null until the TV said something, so the first question is answered at once. */
    fun revisionOf(tvId: String): Long? = reported?.takeIf { it.tvId == tvId }?.state?.revision

    fun withTvs(list: List<RemoteTvV1>): RemoteSession = copy(
        supported = true,
        tvs = list,
        closedTvId = closedTvId?.takeIf { id -> list.none { it.id == id && it.isOpen } },
    )

    fun withoutRemote(): RemoteSession = RemoteSession(supported = false)

    fun open(tvId: String): RemoteSession = copy(lastSteeredId = tvId, pageOpen = true)

    fun close(): RemoteSession = copy(pageOpen = false)

    /**
     * The same state again changes nothing, so the position keeps counting. Any other revision counts, also a smaller one:
     * the questions follow one another, so an answer is never overtaken.
     */
    fun received(tvId: String, state: RemoteStateV1, nowMs: Long): RemoteSession {
        val answered = copy(connectionLost = false)
        val known = reported?.takeIf { it.tvId == tvId }
        if (known != null && state.revision == known.state.revision) return answered
        val next = TimedState(tvId, state, nowMs)
        return answered.copy(reported = next, shown = next)
    }

    fun lost(): RemoteSession = copy(connectionLost = true)

    /** A command is on its way to the followed TV. */
    fun sent(tvId: String, command: RemoteCommandV1, nowMs: Long): RemoteSession = copy(
        lastSteeredId = tvId,
        shown = shown?.let { if (it.tvId == tvId) it.after(command, nowMs) else it },
    )

    /** A command did not arrive: back to what the TV said. */
    fun failed(tvId: String, code: String?): RemoteSession = copy(
        shown = reported,
        closedTvId = if (code == TV_CLOSED_CODE) tvId else closedTvId,
        tvs = if (code == TV_NOT_ALLOWED_CODE) tvs.map { if (it.id == tvId) it.copy(isAllowed = false) else it } else tvs,
    )
}
