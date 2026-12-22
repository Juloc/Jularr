package de.juloc.jularr.phone.player

import androidx.compose.runtime.Composable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import de.juloc.jularr.R
import de.juloc.jularr.core.api.playbackextras.TvV1PlaybackChapter
import de.juloc.jularr.core.api.tvlegacy.TvV1PlaybackAssetInfo
import de.juloc.jularr.core.app.media.EpisodeTitle
import de.juloc.jularr.core.app.player.Chapters
import de.juloc.jularr.core.app.player.TimeText
import de.juloc.jularr.core.app.texts.Texts
import de.juloc.jularr.phone.ui.phoneString
import java.util.Locale

/** The locale of the server's texts, for names and numbers. */
@Composable
internal fun playerLocale(): Locale {
    val texts by Texts.current.collectAsState()
    return texts.locale
}

/** "Staffel 1 · Folge 6"; empty for a film. With [name] the episode's own title follows. */
@Composable
internal fun unitLine(asset: TvV1PlaybackAssetInfo?, name: Boolean): String {
    if (asset == null) return ""
    val season = asset.parentUnitNumber?.let { phoneString(R.string.mobile_player_season, TimeText.number(it)) }
    val episode = asset.unitNumber?.let { phoneString(R.string.mobile_player_episode, TimeText.number(it)) }
    val title = EpisodeTitle.own(asset.unitTitle, asset.unitNumber)?.takeIf { name && it != asset.canonicalTitle }
    return listOfNotNull(season, episode, title).joinToString(" · ")
}

/** "7. Wie im Märchen", "Folge 7" where it has no name of its own, or the title where the file has no number. */
@Composable
internal fun episodeName(asset: TvV1PlaybackAssetInfo): String {
    val own = EpisodeTitle.own(asset.unitTitle, asset.unitNumber)
    val number = asset.unitNumber?.let { TimeText.number(it) } ?: return own ?: asset.canonicalTitle
    return own?.let { "$number. $it" } ?: phoneString(R.string.mobile_player_episode, number)
}

@Composable
internal fun chapterName(chapter: TvV1PlaybackChapter): String =
    Chapters.ownTitle(chapter.title) ?: phoneString(R.string.mobile_player_chapter, (chapter.chapterIndex + 1).toString())

@Composable
internal fun skipLabel(kind: String): String = phoneString(
    when (kind) {
        "intro" -> R.string.mobile_player_skip_intro
        "recap" -> R.string.mobile_player_skip_recap
        "credits" -> R.string.mobile_player_skip_credits
        else -> R.string.mobile_player_skip_preview
    },
)
