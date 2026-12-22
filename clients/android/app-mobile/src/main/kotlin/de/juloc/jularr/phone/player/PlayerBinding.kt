package de.juloc.jularr.phone.player

/** What the player's screen parts draw from and act on; none of them calls the server. */
internal class PlayerBinding(
    val controller: PlayerController,
    val choices: PlayerChoices,
    val screen: PlayerScreenState,
    val prefs: PlayerPrefs,
    val host: PlayerHost,
) {
    val state: PlayerState get() = controller.state

    /** An action of the controls: it also keeps them from fading. */
    inline fun use(action: () -> Unit) {
        screen.touched()
        action()
    }
}
