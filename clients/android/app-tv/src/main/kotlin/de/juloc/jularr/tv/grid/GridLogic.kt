package de.juloc.jularr.tv.grid

/** The pure rules of a list page. */
internal object GridLogic {
    /**
     * The card the remote goes to: the one it was on if it is still there, else the one now standing where it was (the list got
     * shorter), else the first. -1 for an empty list.
     */
    fun focusIndex(keys: List<String>, remembered: String?, was: Int = 0): Int {
        if (keys.isEmpty()) return -1
        val index = keys.indexOf(remembered)
        return if (index >= 0) index else was.coerceIn(0, keys.lastIndex)
    }
}
