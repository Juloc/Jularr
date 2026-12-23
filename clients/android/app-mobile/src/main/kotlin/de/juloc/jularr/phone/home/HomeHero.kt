package de.juloc.jularr.phone.home

import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.combinedClickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.pager.HorizontalPager
import androidx.compose.foundation.pager.PagerState
import androidx.compose.foundation.pager.rememberPagerState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.semantics.selected
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import de.juloc.jularr.R
import de.juloc.jularr.core.app.home.HomeCard
import de.juloc.jularr.core.app.media.ContentFilter
import de.juloc.jularr.phone.ui.Artwork
import de.juloc.jularr.phone.ui.Avatar
import de.juloc.jularr.phone.ui.CardMarkPill
import de.juloc.jularr.phone.ui.MainButton
import de.juloc.jularr.phone.ui.Phone
import de.juloc.jularr.phone.ui.PhoneIcons
import de.juloc.jularr.phone.ui.PhoneTheme
import de.juloc.jularr.phone.ui.Pill
import de.juloc.jularr.phone.ui.SoftButton
import de.juloc.jularr.phone.ui.ThemeChoice
import de.juloc.jularr.phone.ui.ThemeMode
import de.juloc.jularr.phone.ui.accountColor
import de.juloc.jularr.phone.ui.formatText
import de.juloc.jularr.phone.ui.phoneString
import de.juloc.jularr.phone.ui.ratingText

private val HeroHeight = 492.dp
private val PillsHeight = 48.dp
/** Below the status bar: the pills and a little room, where a tap never opens the title. */
private val PillsBand = PillsHeight + 16.dp

/** The filter pills and the account circle. */
@Composable
internal fun HomePills(filter: ContentFilter, account: HomeAccount, callbacks: HomeCallbacks, modifier: Modifier = Modifier) {
    val settings = phoneString(R.string.mobile_settings_title)
    Row(
        modifier.fillMaxWidth().padding(horizontal = 16.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        // The pills touch each other, so no tap between them falls through to the title beneath.
        Row(Modifier.weight(1f)) {
            ContentFilter.entries.forEach { entry ->
                val label = when (entry) {
                    ContentFilter.ALL -> R.string.mobile_filter_all
                    ContentFilter.MOVIES -> R.string.mobile_filter_movies
                    ContentFilter.SERIES -> R.string.mobile_filter_series
                    ContentFilter.ANIME -> R.string.mobile_filter_anime
                }
                Pill(phoneString(label), filter == entry, { callbacks.onFilter(entry) })
            }
        }
        Box(
            Modifier.size(PillsHeight).clickable(onClick = callbacks.onAccount)
                .semantics { contentDescription = settings },
            contentAlignment = Alignment.CenterEnd,
        ) {
            Avatar(account.letter, accountColor(account.colorIndex), 34.dp, 15.sp)
        }
    }
}

/** The titles Home recommends, turned by swiping; the pills lie on top and scroll away with it. */
@Composable
internal fun HomeHero(
    heroes: List<HomeCard>,
    filter: ContentFilter,
    account: HomeAccount,
    remembered: Map<Long, Boolean>,
    canRemember: Boolean,
    callbacks: HomeCallbacks,
) {
    val pager = rememberPagerState { heroes.size }
    LaunchedEffect(pager.settledPage, heroes) { heroes.getOrNull(pager.settledPage)?.let(callbacks.onHeroShown) }
    Box(Modifier.fillMaxWidth().height(HeroHeight)) {
        HorizontalPager(pager, key = { heroes.getOrNull(it)?.key ?: it }) { page ->
            heroes.getOrNull(page)?.let { HeroPage(it, remembered[it.workId], canRemember, callbacks) }
        }
        // On the picture the pills are white in both looks.
        PhoneTheme(ThemeChoice.look.copy(mode = ThemeMode.DARK)) {
            HomePills(filter, account, callbacks, Modifier.statusBarsPadding())
        }
        if (heroes.size > 1) HeroDots(pager, Modifier.align(Alignment.BottomCenter).padding(bottom = 8.dp))
    }
}

@Composable
private fun HeroPage(card: HomeCard, remembered: Boolean?, canRemember: Boolean, callbacks: HomeCallbacks) {
    val colors = Phone.colors
    val page = colors.background
    val top = if (colors.light) Color(0xA00F1013) else page.copy(alpha = 0.72f)
    Box(Modifier.fillMaxSize()) {
        Artwork(card.backdropUrl ?: card.imageUrl, null, Modifier.fillMaxSize())
        Box(
            Modifier.fillMaxSize().background(
                Brush.verticalGradient(
                    0f to top, 0.25f to top.copy(alpha = 0f), 0.42f to page.copy(alpha = 0f),
                    0.78f to page.copy(alpha = 0.88f), 1f to page,
                ),
            ),
        )
        // Swipes of the pager still work above: only the taps end here.
        Box(
            Modifier.fillMaxSize().statusBarsPadding().padding(top = PillsBand).combinedClickable(
                onClickLabel = phoneString(R.string.mobile_details),
                onLongClickLabel = phoneString(R.string.mobile_card_menu),
                onLongClick = { callbacks.onMenu(card, "hero", null) },
                hapticFeedbackEnabled = true,
                onClick = { callbacks.onDetails(card) },
            ),
        )
        Column(Modifier.align(Alignment.BottomStart).padding(start = 16.dp, end = 16.dp, bottom = 29.dp)) {
            Text(
                card.title, fontSize = 32.sp, lineHeight = 36.sp, fontWeight = FontWeight.Medium,
                maxLines = 2, overflow = TextOverflow.Ellipsis,
            )
            Row(
                Modifier.padding(top = 8.dp),
                horizontalArrangement = Arrangement.spacedBy(14.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                card.rating?.takeIf { it > 0 }?.let { Text(ratingText(it), color = colors.meta, fontSize = 14.5.sp) }
                card.year?.let { Text(it.toString(), color = colors.meta, fontSize = 14.5.sp) }
                Text(formatText(card.format), color = colors.meta, fontSize = 14.5.sp)
                CardMarkPill(card.mark, Modifier.clip(CircleShape).background(colors.soft), onPicture = false)
            }
            Row(Modifier.padding(top = 16.dp), horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                if (card.inLibrary) {
                    MainButton(phoneString(R.string.mobile_play), { callbacks.onPlay(card) }, Modifier.weight(1f), PhoneIcons.Play)
                } else {
                    MainButton(phoneString(R.string.mobile_details), { callbacks.onDetails(card) }, Modifier.weight(1f), PhoneIcons.Info)
                }
                if (canRemember) {
                    SoftButton(
                        phoneString(R.string.mobile_remember), { callbacks.onRemember(card) },
                        Modifier.weight(1f).semantics { selected = remembered == true },
                        if (remembered == true) PhoneIcons.HeartFilled else PhoneIcons.Heart,
                    )
                }
            }
        }
    }
}

/** One dot per title; the current one is longer. */
@Composable
private fun HeroDots(pager: PagerState, modifier: Modifier) {
    val color = Phone.colors.text
    Row(modifier, horizontalArrangement = Arrangement.spacedBy(6.dp)) {
        repeat(pager.pageCount) { index ->
            val on = index == pager.currentPage
            Box(Modifier.alpha(if (on) 0.95f else 0.3f).size(width = if (on) 22.dp else 6.dp, height = 6.dp).clip(CircleShape).background(color))
        }
    }
}
