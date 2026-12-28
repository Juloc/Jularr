package de.juloc.jularr.tv.player

/** The remote's keys as the player understands them. BACK has its own path, [PlayerLogic.back]. */
enum class PlayerKey { LEFT, RIGHT, UP, DOWN, OK, PLAY_PAUSE, PLAY, PAUSE }

/** What the remote is on while the controls show; the order of the bottom row is the order here. */
enum class PlayerFocus { BACK, SKIP, BAR, PREVIOUS, PLAY, NEXT, AUDIO, SUBTITLES, SETTINGS }

enum class PanelId {
    AUDIO, SUBTITLES, SETTINGS, SYNC, TEMPO, TWO_POINT, QUALITY, SPEED, SKIP, NEXT_EPISODE, FORMAT,
    APPEARANCE, SECOND, SUBTITLE_SYNC, SUBTITLE_TEMPO, SUBTITLE_TWO_POINT, SEARCH, SEARCH_RESULTS;

    /** Beside these the picture stays readable, for what they change is a subtitle on it. */
    val isAboutSubtitles: Boolean get() = this == SUBTITLES || this >= APPEARANCE
}

/** A panel on top of the stack; [row] below zero means "the ticked row, else the first". */
data class PanelPage(val id: PanelId, val row: Int = -1)

enum class EndCardButton { PLAY_NEXT, WATCH_CREDITS }

data class PlayerUi(
    val controls: Boolean = false,
    val focus: PlayerFocus = PlayerFocus.BAR,
    val panels: List<PanelPage> = emptyList(),
    /** The focused chapter while the chapter row is open. */
    val chapter: Int? = null,
    /** Where the remote has moved the knob but not yet sought. */
    val previewMs: Long? = null,
    val endCard: EndCardButton? = null,
    /** The viewer chose to watch the credits, so the card stays away until the video ends. */
    val creditsWatched: Boolean = false,
) {
    val panel: PanelPage? get() = panels.lastOrNull()
}

sealed interface PlayerEffect {
    data object TogglePlayback : PlayerEffect
    data object Play : PlayerEffect
    data object Pause : PlayerEffect
    data class SeekTo(val positionMs: Long) : PlayerEffect
    data object SkipSegment : PlayerEffect
    data object PreviousEpisode : PlayerEffect
    data object NextEpisode : PlayerEffect
    data object Exit : PlayerEffect
    data class Activate(val action: RowAction) : PlayerEffect
    data class Adjust(val action: RowAction, val direction: Int, val repeat: Int) : PlayerEffect
}

data class PlayerStep(val ui: PlayerUi, val effects: List<PlayerEffect> = emptyList())

/** What the reducer needs to know about the video and the open panel. */
data class PlayerContext(
    val positionMs: Long = 0,
    val durationMs: Long = 0,
    val backMs: Long = 10_000,
    val forwardMs: Long = 30_000,
    val hasPrevious: Boolean = false,
    val hasNext: Boolean = false,
    val chapterStarts: List<Long> = emptyList(),
    val skipVisible: Boolean = false,
    val rows: List<PanelRow> = emptyList(),
)
