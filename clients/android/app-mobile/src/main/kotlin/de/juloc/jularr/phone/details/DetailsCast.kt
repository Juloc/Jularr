package de.juloc.jularr.phone.details

import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyListScope
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import de.juloc.jularr.R
import de.juloc.jularr.core.app.details.DetailsPerson
import de.juloc.jularr.core.app.details.DetailsState
import de.juloc.jularr.core.app.media.CardMark
import de.juloc.jularr.phone.ui.Artwork
import de.juloc.jularr.phone.ui.Phone
import de.juloc.jularr.phone.ui.PosterCard
import de.juloc.jularr.phone.ui.phoneString

internal fun LazyListScope.castAndRelated(state: DetailsState, callbacks: DetailsCallbacks) {
    if (state.people.isNotEmpty()) {
        item(key = "cast", contentType = "cast") {
            Column {
                SectionTitle(phoneString(R.string.mobile_details_cast))
                LazyRow(contentPadding = PaddingValues(horizontal = 16.dp), horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                    items(state.people, key = { it.personId }) { person ->
                        PersonCircle(person) { callbacks.onPerson(person.personId, person.roleId) }
                    }
                }
            }
        }
    }
    if (state.related.isNotEmpty()) {
        item(key = "related", contentType = "related") {
            Column {
                SectionTitle(phoneString(R.string.mobile_details_related))
                LazyRow(contentPadding = PaddingValues(horizontal = 16.dp), horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                    items(state.related, key = { it.workId }) { title ->
                        PosterCard(
                            title.title, title.imageUrl, CardMark.None,
                            onPlay = { callbacks.onRelatedPlay(title) },
                            onDetails = { callbacks.onRelatedDetails(title) },
                            onMenu = { callbacks.onRelatedMenu(title) },
                            playsOnTap = title.available,
                        )
                    }
                }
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
            if (person.imageUrl != null) Artwork(person.imageUrl, null, Modifier.size(76.dp))
        }
        Text(person.name, fontSize = 13.sp, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.padding(top = 8.dp))
        person.line?.let {
            Text(it, color = Phone.colors.muted, fontSize = 12.5.sp, maxLines = 1, overflow = TextOverflow.Ellipsis, textAlign = TextAlign.Center)
        }
    }
}
