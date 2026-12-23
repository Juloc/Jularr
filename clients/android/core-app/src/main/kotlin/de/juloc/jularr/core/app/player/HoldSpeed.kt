package de.juloc.jularr.core.app.player

/** Double speed while the picture is held: the former speed comes back afterwards, and nothing is stored. */
class HoldSpeed(private val read: () -> Float, private val write: (Float) -> Unit) {
    private var former: Float? = null

    /** False when nothing plays, or it already runs fast. */
    fun start(playing: Boolean): Boolean {
        if (!playing || former != null) return false
        former = read()
        write(FAST)
        return true
    }

    /** Safe to call at any time, also twice. */
    fun end() {
        val back = former ?: return
        former = null
        write(back)
    }

    companion object {
        const val FAST = 2f
        /** A finger that rests this long holds. */
        const val HOLD_MS = 400L
    }
}
