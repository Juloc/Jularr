package de.juloc.jularr.phone.remote

import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.text.TextRange
import androidx.compose.ui.text.input.TextFieldValue
import de.juloc.jularr.core.app.home.HomeCard
import de.juloc.jularr.core.app.media.Answer
import de.juloc.jularr.core.app.search.SEARCH_DELAY_MS
import de.juloc.jularr.core.app.search.SearchFilters
import de.juloc.jularr.phone.session.CurrentAccount
import de.juloc.jularr.phone.session.MenuTitle
import kotlinx.coroutines.delay

/** Connects typing for the TV: the field goes to the TV, the hits come from the phone's search. */
@Composable
internal fun TypingRoute(account: CurrentAccount, tvValue: String) {
    val remote = account.remote
    // The TV's value only fills the field; from then on the phone's text is the one that counts.
    var field by rememberSaveable(stateSaver = TextFieldValue.Saver) {
        mutableStateOf(TextFieldValue(tvValue, TextRange(tvValue.length)))
    }
    var hits by remember { mutableStateOf(emptyList<HomeCard>()) }
    val query = field.text.trim()
    LaunchedEffect(query) {
        if (query.isEmpty()) {
            hits = emptyList()
            return@LaunchedEffect
        }
        delay(SEARCH_DELAY_MS)
        val answer = remote.search.page(query, SearchFilters(), 1, emptyMap())
        if (answer is Answer.Ok) hits = answer.value.cards
    }
    val callbacks = remember(account) {
        fun details(card: HomeCard) {
            remote.closePage()
            account.titles.openDetails(card.workId)
        }
        HitCallbacks(
            onPlay = { card -> if (card.inLibrary) remote.playTitle(card.workId) { details(card) } else details(card) },
            onDetails = ::details,
            onMenu = { card ->
                account.titles.openMenu(
                    MenuTitle(card.workId, card.title, null, card.imageUrl, wide = false, playable = card.inLibrary),
                )
            },
        )
    }
    TypingView(
        field,
        onChange = {
            if (it.text.length <= MAX_FIELD) {
                if (it.text != field.text) remote.type(it.text)
                field = it
            }
        },
        onSubmit = remote::submitText,
        onClear = {
            field = TextFieldValue()
            remote.type("")
        },
        hits = hits,
        callbacks = callbacks,
    )
}

private const val MAX_FIELD = 200
