package de.juloc.jularr.phone.grid

import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import de.juloc.jularr.core.app.home.HomeCard
import de.juloc.jularr.phone.session.MenuTitle
import de.juloc.jularr.phone.session.TitleActions
import de.juloc.jularr.phone.ui.formatText

/** The three ways of a card outside Home. A title that is not here opens its details instead of playing. */
internal class CardActions(
    val play: (HomeCard) -> Unit,
    val details: (HomeCard) -> Unit,
    val menu: (card: HomeCard, subtitle: String) -> Unit,
)

@Composable
internal fun rememberCardActions(titles: TitleActions, onUsed: () -> Unit = {}): CardActions = remember(titles, onUsed) {
    CardActions(
        play = {
            onUsed()
            if (it.inLibrary) titles.play(it.workId, null) else titles.openDetails(it.workId)
        },
        details = {
            onUsed()
            titles.openDetails(it.workId)
        },
        menu = { card, subtitle ->
            onUsed()
            titles.openMenu(
                MenuTitle(card.workId, card.title, subtitle, card.imageUrl, wide = false, playable = card.inLibrary),
            )
        },
    )
}

/** "2022 · Serie". */
@Composable
internal fun cardSubtitle(card: HomeCard): String = listOfNotNull(card.year?.toString(), formatText(card.format)).joinToString(" · ")
