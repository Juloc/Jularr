package de.juloc.jularr.phone.player

/** What the screen asks of the activity. */
internal class PlayerHost(
    val close: () -> Unit,
    val pictureInPicture: () -> Unit,
    val orientation: PlayerOrientation,
)
