package de.juloc.jularr.tv.home

import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxScope
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.requiredHeight
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material.icons.outlined.Add
import androidx.compose.material.icons.outlined.Check
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.drawWithCache
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.focus.onFocusChanged
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.text.style.TextOverflow
import androidx.tv.material3.Button
import androidx.tv.material3.Icon
import androidx.tv.material3.MaterialTheme
import androidx.tv.material3.Text
import de.juloc.jularr.tv.R
import de.juloc.jularr.tv.TvArtwork
import de.juloc.jularr.tv.TvContentFilter
import de.juloc.jularr.tv.TvUpdateHint
import de.juloc.jularr.tv.tvFocusRing
import de.juloc.jularr.tv.tvString

/** What the hero's buttons do. */
internal class HomeHeroActions(
    val onPlay: () -> Unit,
    val onDetails: () -> Unit,
    val onRemember: () -> Unit,
)

private const val BACKDROP_SHADE_START = 0.26f
private const val BACKDROP_SHADE_END = 0.62f
private const val BACKDROP_SHADE_ALPHA = 0.8f
private const val BACKDROP_FLOOR_START = 0.02f
private const val BACKDROP_FLOOR_END = 0.48f
private const val BUTTON_FILL_ALPHA = 0.12f
private const val OVERVIEW_ALPHA = 0.82f

/**
 * The first item of Home: filter chips, and under them the title Home recommends with its backdrop on the right.
 * Its height is fixed, so the rows below never move when it fills in. [message] takes the place of the title when there is nothing to show.
 */
@Composable
internal fun HomeHeroSection(
    hero: HomeHero?,
    remembered: Boolean?,
    canRemember: Boolean,
    filter: TvContentFilter,
    libraryOnly: Boolean,
    quietLine: String?,
    updateHint: TvUpdateHint?,
    serverOrigin: String,
    requestHeaders: Map<String, String>,
    firstButton: FocusRequester?,
    actions: HomeHeroActions,
    onFilter: (TvContentFilter) -> Unit,
    onLibraryOnly: (Boolean) -> Unit,
    onOpenUpdate: () -> Unit,
    onFocused: () -> Unit,
    message: (@Composable BoxScope.() -> Unit)?,
) {
    Box(Modifier.fillMaxWidth().height(HomeDimens.HeroHeight)) {
        if (hero != null) {
            HeroBackdrop(hero.card.backdropUrl, serverOrigin, requestHeaders, Modifier.align(Alignment.TopEnd))
        }
        HomeFilterBar(
            selected = filter,
            libraryOnly = libraryOnly,
            onSelect = onFilter,
            onLibraryOnly = onLibraryOnly,
            onFocused = onFocused,
            modifier = Modifier.padding(start = HomeDimens.ContentStart),
        )
        quietLine?.let {
            Text(
                it,
                style = MaterialTheme.typography.bodySmall,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
                modifier = Modifier.padding(start = HomeDimens.ContentStart, top = HomeDimens.NoticeTop),
            )
        }
        updateHint?.let { hint ->
            Button(onClick = onOpenUpdate, modifier = Modifier.align(Alignment.TopEnd).padding(end = HomeDimens.EdgeEnd)) {
                Text(
                    when (hint) {
                        is TvUpdateHint.Required -> tvString(R.string.tv_update_hint_required)
                        is TvUpdateHint.Available -> tvString(R.string.tv_update_hint_available, hint.version)
                    },
                )
            }
        }
        if (hero != null) {
            HeroText(hero, remembered, canRemember, firstButton, actions, onFocused, Modifier.align(Alignment.BottomStart))
        }
        message?.invoke(this)
    }
}

@Composable
private fun HeroBackdrop(url: String?, serverOrigin: String, requestHeaders: Map<String, String>, modifier: Modifier) {
    val page = MaterialTheme.colorScheme.background
    Box(
        modifier
            .width(HomeDimens.HeroBackdropWidth)
            .requiredHeight(HomeDimens.HeroHeight + HomeDimens.EdgeTop)
            .offset(y = -HomeDimens.EdgeTop)
            .drawWithCache {
                val side = Brush.horizontalGradient(
                    0f to page,
                    BACKDROP_SHADE_START to page.copy(alpha = BACKDROP_SHADE_ALPHA),
                    BACKDROP_SHADE_END to Color.Transparent,
                )
                val floor = Brush.verticalGradient(
                    0f to Color.Transparent,
                    1f - BACKDROP_FLOOR_END to Color.Transparent,
                    1f - BACKDROP_FLOOR_START to page,
                )
                onDrawWithContent {
                    drawContent()
                    drawRect(side)
                    drawRect(floor)
                }
            },
    ) {
        if (url != null) TvArtwork(url, serverOrigin, requestHeaders, contentDescription = null, modifier = Modifier.matchParentSize())
    }
}

@Composable
private fun HeroText(
    hero: HomeHero,
    remembered: Boolean?,
    canRemember: Boolean,
    firstButton: FocusRequester?,
    actions: HomeHeroActions,
    onFocused: () -> Unit,
    modifier: Modifier,
) {
    val card = hero.card
    val scheme = MaterialTheme.colorScheme
    Column(modifier.padding(start = HomeDimens.ContentStart, bottom = HomeDimens.HeroTextBottom).width(HomeDimens.HeroTextWidth)) {
        Text(homeHeroLabelText(hero.label), style = MaterialTheme.typography.labelLarge, color = scheme.primary, fontSize = HomeDimens.HeroLabelSize)
        Text(
            card.title,
            color = scheme.onSurface,
            fontSize = HomeDimens.HeroTitleSize,
            lineHeight = HomeDimens.HeroTitleLine,
            maxLines = HomeDimens.HeroTitleLines,
            overflow = TextOverflow.Ellipsis,
            modifier = Modifier.padding(top = HomeDimens.HeroLabelGap, bottom = HomeDimens.HeroTitleGap),
        )
        HeroFacts(card)
        card.overview?.takeIf { it.isNotBlank() }?.let { overview ->
            Text(
                overview,
                color = scheme.onSurface.copy(alpha = OVERVIEW_ALPHA),
                fontSize = HomeDimens.HeroOverviewSize,
                lineHeight = HomeDimens.HeroOverviewLine,
                maxLines = HomeDimens.HeroOverviewLines,
                overflow = TextOverflow.Ellipsis,
            )
        }
        Row(Modifier.padding(top = HomeDimens.HeroButtonsGap), horizontalArrangement = Arrangement.spacedBy(HomeDimens.ButtonSpacing)) {
            val first = if (firstButton != null) Modifier.focusRequester(firstButton) else Modifier
            if (card.inLibrary) {
                HeroButton(tvString(R.string.tv_home_hero_play), Icons.Filled.PlayArrow, actions.onPlay, first, onFocused)
            }
            HeroButton(tvString(R.string.tv_home_hero_details), null, actions.onDetails, if (card.inLibrary) Modifier else first, onFocused)
            if (canRemember) {
                val done = remembered == true
                HeroButton(
                    tvString(if (done) R.string.tv_home_hero_remembered else R.string.tv_home_hero_remember),
                    if (done) Icons.Outlined.Check else Icons.Outlined.Add,
                    actions.onRemember, Modifier, onFocused,
                )
            }
        }
    }
}

@Composable
private fun HeroFacts(card: HomeCard) {
    val facts = listOfNotNull(
        card.rating?.takeIf { it > 0 }?.let { "★ " + "%.1f".format(it) },
        card.year?.toString(),
        homeFormatText(card.format),
    )
    Row(horizontalArrangement = Arrangement.spacedBy(HomeDimens.HeroMetaSpacing), modifier = Modifier.padding(bottom = HomeDimens.HeroMetaGap)) {
        facts.forEach { Text(it, color = MaterialTheme.colorScheme.onSurfaceVariant, fontSize = HomeDimens.HeroMetaSize, modifier = Modifier.alignByBaseline()) }
    }
}

@Composable
private fun HeroButton(label: String, icon: ImageVector?, onClick: () -> Unit, modifier: Modifier, onFocused: () -> Unit) {
    var focused by remember { mutableStateOf(false) }
    val scheme = MaterialTheme.colorScheme
    val corner = HomeDimens.ButtonHeight / 2
    Row(
        modifier
            .onFocusChanged {
                focused = it.isFocused
                if (it.isFocused) onFocused()
            }
            .tvFocusRing(scheme.onSurface, corner) { focused }
            .clip(RoundedCornerShape(corner))
            .background(if (focused) scheme.inverseSurface else scheme.onSurface.copy(alpha = BUTTON_FILL_ALPHA))
            .clickable(interactionSource = null, indication = null, onClick = onClick)
            .height(HomeDimens.ButtonHeight)
            .padding(horizontal = HomeDimens.ButtonPadding),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(HomeDimens.ButtonIconGap),
    ) {
        val color = if (focused) scheme.inverseOnSurface else scheme.onSurface
        if (icon != null) Icon(icon, contentDescription = null, tint = color, modifier = Modifier.size(HomeDimens.ButtonIcon))
        Text(label, color = color, fontSize = HomeDimens.ButtonTextSize)
    }
}
