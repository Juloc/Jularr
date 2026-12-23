package de.juloc.jularr.phone.person

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyListScope
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import de.juloc.jularr.R
import de.juloc.jularr.core.app.media.TagPlace
import de.juloc.jularr.core.app.person.PersonRole
import de.juloc.jularr.core.app.person.PersonTitle
import de.juloc.jularr.phone.ui.Artwork
import de.juloc.jularr.phone.ui.BackButton
import de.juloc.jularr.phone.ui.CoverLook
import de.juloc.jularr.phone.ui.SeeCovers
import de.juloc.jularr.phone.ui.MessageState
import de.juloc.jularr.phone.ui.Phone
import de.juloc.jularr.phone.ui.PhoneIcons
import de.juloc.jularr.phone.ui.PosterCard
import de.juloc.jularr.phone.ui.StatusScrim
import de.juloc.jularr.phone.ui.bottomBarHeight
import de.juloc.jularr.phone.ui.phoneString
import de.juloc.jularr.phone.ui.rememberScrolled
import de.juloc.jularr.phone.ui.sideBarsPadding

internal class PersonCallbacks(
    val onBack: () -> Unit,
    val onRetry: () -> Unit,
    val onPlay: (PersonTitle) -> Unit,
    val onDetails: (PersonTitle) -> Unit,
    val onMenu: (PersonTitle) -> Unit,
)

private const val COLUMNS = 3

@Composable
internal fun PersonScreen(state: PersonState, role: PersonRole?, callbacks: PersonCallbacks) {
    val data = state.data
    val list = rememberLazyListState()
    SeeCovers(remember(data) { data?.rows?.let { rows -> (rows.inLibrary + rows.more).map { it.fact } }.orEmpty() })
    Box(Modifier.fillMaxSize().background(Phone.colors.background)) {
        if (data == null && state.failed) {
            MessageState(
                phoneString(R.string.mobile_state_offline), icon = PhoneIcons.Offline,
                action = phoneString(R.string.mobile_state_retry), onAction = callbacks.onRetry,
            )
        } else {
            LazyColumn(
                Modifier.fillMaxSize().sideBarsPadding(), list,
                contentPadding = PaddingValues(bottom = 24.dp + bottomBarHeight()),
            ) {
                item(key = "person") {
                    Column(
                        Modifier.fillMaxWidth().statusBarsPadding().padding(top = 60.dp, start = 16.dp, end = 16.dp),
                        horizontalAlignment = Alignment.CenterHorizontally,
                    ) {
                        Box(Modifier.size(116.dp).clip(CircleShape).background(Phone.colors.high), contentAlignment = Alignment.Center) {
                            Text(data?.name?.take(1)?.uppercase().orEmpty(), color = Phone.colors.muted, fontSize = 40.sp)
                            data?.imageUrl?.let { Artwork(it, null, Modifier.size(116.dp), fill = Color.Transparent) }
                        }
                        Text(
                            data?.name.orEmpty(), fontSize = 25.sp, fontWeight = FontWeight.Medium, textAlign = TextAlign.Center,
                            modifier = Modifier.padding(top = 14.dp),
                        )
                        role?.let { Text(roleName(it), color = Phone.colors.meta, fontSize = 14.5.sp, modifier = Modifier.padding(top = 8.dp)) }
                    }
                }
                val rows = data?.rows
                if (rows == null) {
                    if (!state.failed) item(key = "loading") { PersonSkeleton() }
                    else item(key = "failed") {
                        MessageState(
                            phoneString(R.string.mobile_state_offline), Modifier.fillParentMaxHeight(0.5f),
                            action = phoneString(R.string.mobile_state_retry), onAction = callbacks.onRetry,
                        )
                    }
                } else {
                    library(rows.inLibrary, callbacks)
                    more(rows.more, callbacks)
                }
            }
        }
        StatusScrim(rememberScrolled(list))
        BackButton(callbacks.onBack)
    }
}

private fun LazyListScope.library(titles: List<PersonTitle>, callbacks: PersonCallbacks) {
    if (titles.isEmpty()) return
    item(key = "library") {
        Column {
            SectionTitle(phoneString(R.string.mobile_person_in_library))
            LazyRow(contentPadding = PaddingValues(horizontal = 16.dp), horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                items(titles, key = { it.workId }) { Poster(it, callbacks) }
            }
        }
    }
}

private fun LazyListScope.more(titles: List<PersonTitle>, callbacks: PersonCallbacks) {
    if (titles.isEmpty()) return
    item(key = "more-title") { SectionTitle(phoneString(R.string.mobile_person_more)) }
    items(titles.chunked(COLUMNS), key = { "more:${it.first().workId}" }) { line ->
        Row(Modifier.padding(horizontal = 16.dp, vertical = 7.dp), horizontalArrangement = Arrangement.spacedBy(10.dp)) {
            line.forEach { Poster(it, callbacks, Modifier.weight(1f), fill = true) }
            repeat(COLUMNS - line.size) { Box(Modifier.weight(1f)) }
        }
    }
}

@Composable
private fun Poster(title: PersonTitle, callbacks: PersonCallbacks, modifier: Modifier = Modifier, fill: Boolean = false) {
    val play = { if (title.available) callbacks.onPlay(title) else callbacks.onDetails(title) }
    val details = { callbacks.onDetails(title) }
    val look = CoverLook(title.workId, TagPlace.BOTH, units = title.units)
    val menu = { callbacks.onMenu(title) }
    if (fill) {
        PosterCard(title.title, title.imageUrl, title.mark, play, details, menu, modifier, playsOnTap = title.available, size = null, look = look)
    } else {
        PosterCard(title.title, title.imageUrl, title.mark, play, details, menu, modifier, playsOnTap = title.available, look = look)
    }
}

@Composable
private fun SectionTitle(text: String) {
    Text(text, fontSize = 18.sp, lineHeight = 21.sp, fontWeight = FontWeight.Medium, modifier = Modifier.padding(start = 16.dp, end = 16.dp, top = 22.dp, bottom = 11.dp))
}

@Composable
private fun PersonSkeleton() {
    Row(Modifier.padding(start = 16.dp, end = 16.dp, top = 50.dp), horizontalArrangement = Arrangement.spacedBy(10.dp)) {
        repeat(COLUMNS) { Box(Modifier.weight(1f).size(119.dp, 178.dp).clip(androidx.compose.foundation.shape.RoundedCornerShape(10.dp)).background(Phone.colors.high)) }
    }
}

@Composable
private fun roleName(role: PersonRole): String = phoneString(
    when (role) {
        PersonRole.Actor -> R.string.mobile_person_role_actor
        PersonRole.Guest -> R.string.mobile_person_role_guest
        PersonRole.Director -> R.string.mobile_person_role_director
        PersonRole.Writer -> R.string.mobile_person_role_writer
        PersonRole.Music -> R.string.mobile_person_role_music
        PersonRole.Idea -> R.string.mobile_person_role_idea
        PersonRole.Author -> R.string.mobile_person_role_author
        PersonRole.Illustrator -> R.string.mobile_person_role_illustrator
        PersonRole.Art -> R.string.mobile_person_role_art
        PersonRole.Developer -> R.string.mobile_person_role_developer
        PersonRole.Voice -> R.string.mobile_person_role_voice
        PersonRole.Translator -> R.string.mobile_person_role_translator
    },
)
