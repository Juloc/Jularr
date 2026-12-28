package de.juloc.jularr.core.app.player

/** How far a jump goes back and forward, in seconds. */
data class JumpSeconds(val back: Int, val forward: Int) {
    companion object {
        val CHOICES = listOf(5, 10, 15, 30, 60)
        const val BACK = 10
        const val FORWARD = 30

        /**
         * From what is stored: [back] and [forward], or [both], the one number of earlier versions, which counts for both
         * sides. A value that is not offered falls back to the default.
         */
        fun of(back: Int?, forward: Int?, both: Int?) = JumpSeconds(
            (back ?: both)?.takeIf { it in CHOICES } ?: BACK,
            (forward ?: both)?.takeIf { it in CHOICES } ?: FORWARD,
        )
    }
}
