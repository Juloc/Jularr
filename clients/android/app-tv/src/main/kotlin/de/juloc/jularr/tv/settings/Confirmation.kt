package de.juloc.jularr.tv.settings

/** An action that asks once before it happens: asking, then confirming or giving up. */
internal data class Confirmation<T>(val pending: T? = null) {
    fun ask(target: T): Confirmation<T> = Confirmation(target)

    fun cancel(): Confirmation<T> = Confirmation()

    /** The next state and what to do now: the pending target once, or nothing. */
    fun confirm(): Pair<Confirmation<T>, T?> = Confirmation<T>() to pending
}
