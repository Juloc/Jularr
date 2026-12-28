package de.juloc.jularr.phone.details

import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyListScope
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.clipToBounds
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import de.juloc.jularr.R
import de.juloc.jularr.core.app.details.DetailsPerson
import de.juloc.jularr.core.app.details.DetailsState
import de.juloc.jularr.core.app.media.CardMark
import de.juloc.jularr.core.app.media.CoverFact
import de.juloc.jularr.core.app.media.TagPlace
import de.juloc.jularr.phone.ui.Artwork
import de.juloc.jularr.phone.ui.Chip
import de.juloc.jularr.phone.ui.CoverLook
import de.juloc.jularr.phone.ui.SeeCovers
import de.juloc.jularr.phone.ui.Phone
import de.juloc.jularr.phone.ui.PosterCard
import de.juloc.jularr.phone.ui.phoneString

private const val CAST_PLACEHOLDERS = 5

internal fun LazyListScope.castAndRelated(state: DetailsState, callbacks: DetailsCallbacks) {
    cast(state, callbacks)
    if (state.related.isNotEmpty()) {
        item(key = "related", contentType = "related") {
            Column {
                SectionTitle(phoneString(R.string.mobile_details_related))
                SeeCovers(remember(state.related) { state.related.map { CoverFact(it.workId) } })
                LazyRow(contentPadding = PaddingValues(horizontal = 16.dp), horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                    items(state.related, key = { it.workId }) { title ->
                        PosterCard(
                            title.title, title.imageUrl, CardMark.None,
                            onPlay = { callbacks.onRelatedPlay(title) },
                            onDetails = { callbacks.onRelatedDetails(title) },
                            onMenu = { callbacks.onRelatedMenu(title) },
                            playsOnTap = title.available,
                            look = CoverLook(title.workId, TagPlace.BOTH),
                        )
                    }
                }
            }
        }
    }
}

/** The cast: placeholders while it loads, a retry when that fails, nothing when a title has none. */
private fun LazyListScope.cast(state: DetailsState, callbacks: DetailsCallbacks) {
    val people = state.people
    if (people != null && people.isEmpty()) return
    item(key = "cast", contentType = "cast") {
        Column {
            SectionTitle(phoneString(R.string.mobile_details_cast))
            when {
                people != null -> LazyRow(
                    contentPadding = PaddingValues(horizontal = 16.dp), horizontalArrangement = Arrangement.spacedBy(10.dp),
                ) {
                    items(people, key = { it.personId }) { person ->
                        PersonCircle(person) { callbacks.onPerson(person.personId, person.roleId) }
                    }
                }
                state.peopleFailed -> CastFailed(callbacks.onRetryPeople)
                else -> CastPlaceholders()
            }
        }
    }
}

@Composable
private fun CastFailed(onRetry: () -> Unit) {
    Column(Modifier.padding(horizontal = 16.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
        Text(phoneString(R.string.mobile_details_cast_error), color = Phone.colors.muted, fontSize = 14.sp)
        Chip(phoneString(R.string.mobile_state_retry), onRetry)
    }
}

/** Circles and lines of the size the people take. */
@Composable
private fun CastPlaceholders() {
    val fill = Phone.colors.high
    Row(Modifier.padding(horizontal = 16.dp).clipToBounds(), horizontalArrangement = Arrangement.spacedBy(10.dp)) {
        repeat(CAST_PLACEHOLDERS) {
            Column(Modifier.width(84.dp), horizontalAlignment = Alignment.CenterHorizontally) {
                Box(Modifier.size(76.dp).clip(CircleShape).background(fill))
                Text(" ", Modifier.padding(top = 8.dp).width(60.dp).clip(CircleShape).background(fill), fontSize = 13.sp)
                Text(" ", fontSize = 12.5.sp)
            }
        }
    }
}

@Composable
private fun SectionTitle(text: String) {
    Text(text, fontSize = 18.sp, lineHeight = 21.sp, fontWeight = FontWeight.Medium, modifier = Modifier.padding(start = 16.dp, end = 16.dp, top = 22.dp, bottom = 11.dp))
}

@Composable
private fun PersonCircle(person: DetailsPerson, onClick: () -> Unit) {
    Column(Modifier.width(84.dp).clickable(onClick = onClick), horizontalAlignment = Alignment.CenterHorizontally) {
        Box(Modifier.size(76.dp).clip(CircleShape).background(Phone.colors.high), contentAlignment = Alignment.Center) {
            Text(person.name.take(1).uppercase(), color = Phone.colors.muted, fontSize = 24.sp)
            // No fill over the initial: it stays while the picture loads, and when there is none to get.
            if (person.imageUrl != null) Artwork(person.imageUrl, null, Modifier.size(76.dp), fill = Color.Transparent)
        }
        Text(person.name, fontSize = 13.sp, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.padding(top = 8.dp))
        person.line?.let {
            Text(it, color = Phone.colors.muted, fontSize = 12.5.sp, maxLines = 1, overflow = TextOverflow.Ellipsis, textAlign = TextAlign.Center)
        }
    }
}
