package de.juloc.jularr.phone.remote

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.platform.LocalSoftwareKeyboardController
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.input.TextFieldValue
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import de.juloc.jularr.R
import de.juloc.jularr.core.app.home.HomeCard
import de.juloc.jularr.core.app.media.CardMark
import de.juloc.jularr.core.app.media.TagPlace
import de.juloc.jularr.phone.player.RoundButton
import de.juloc.jularr.phone.ui.Phone
import de.juloc.jularr.phone.ui.PhoneIcons
import de.juloc.jularr.phone.ui.CoverLook
import de.juloc.jularr.phone.ui.PosterCard
import de.juloc.jularr.phone.ui.SeeCovers
import de.juloc.jularr.phone.ui.phoneString

internal class HitCallbacks(val onPlay: (HomeCard) -> Unit, val onDetails: (HomeCard) -> Unit, val onMenu: (HomeCard) -> Unit)

/** The field of the TV, typed on the phone, with the phone's own hits below. */
@Composable
internal fun TypingView(
    field: TextFieldValue,
    onChange: (TextFieldValue) -> Unit,
    onSubmit: () -> Unit,
    onClear: () -> Unit,
    hits: List<HomeCard>,
    callbacks: HitCallbacks,
) {
    val colors = Phone.colors
    val label = phoneString(R.string.mobile_remote_search_on_tv)
    val focus = remember { FocusRequester() }
    val keyboard = LocalSoftwareKeyboardController.current
    LaunchedEffect(Unit) {
        focus.requestFocus()
        keyboard?.show()
    }
    Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState())) {
        Heading(label)
        Row(
            Modifier.padding(horizontal = 16.dp).fillMaxWidth().height(52.dp).clip(CircleShape).background(colors.soft)
                .border(2.dp, colors.text, CircleShape).padding(start = 20.dp, end = 4.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            BasicTextField(
                field, onChange,
                Modifier.weight(1f).focusRequester(focus).semantics { contentDescription = label },
                singleLine = true,
                textStyle = TextStyle(color = colors.text, fontSize = 16.sp),
                cursorBrush = SolidColor(colors.text),
                keyboardOptions = KeyboardOptions(imeAction = ImeAction.Search),
                keyboardActions = KeyboardActions(onSearch = { onSubmit() }),
            )
            if (field.text.isNotEmpty()) {
                RoundButton(PhoneIcons.Close, phoneString(R.string.mobile_search_clear), onClear, tint = colors.muted)
            }
        }
        if (hits.isEmpty()) return@Column
        Heading(phoneString(R.string.mobile_remote_hits))
        SeeCovers(remember(hits) { hits.map { it.fact } })
        LazyRow(contentPadding = PaddingValues(horizontal = 16.dp), horizontalArrangement = Arrangement.spacedBy(10.dp)) {
            items(hits, key = { it.key }) { card ->
                PosterCard(
                    card.title, card.imageUrl, CardMark.None,
                    onPlay = { callbacks.onPlay(card) },
                    onDetails = { callbacks.onDetails(card) },
                    onMenu = { callbacks.onMenu(card) },
                    playsOnTap = card.inLibrary,
                    look = CoverLook(card.workId, TagPlace.BOTH, units = card.units),
                )
            }
        }
        Box(Modifier.height(16.dp))
    }
}

@Composable
private fun Heading(text: String) {
    Text(
        text, color = Phone.colors.muted, fontSize = 13.5.sp, fontWeight = FontWeight.Medium,
        modifier = Modifier.padding(start = 20.dp, end = 20.dp, top = 10.dp, bottom = 9.dp),
    )
}
