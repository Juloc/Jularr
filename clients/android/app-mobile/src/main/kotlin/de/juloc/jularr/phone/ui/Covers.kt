package de.juloc.jularr.phone.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.wrapContentHeight
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material3.Icon
import androidx.compose.material3.Text
import androidx.compose.material3.ripple
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.compositionLocalOf
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import de.juloc.jularr.R
import de.juloc.jularr.core.app.media.AvailabilityTag
import de.juloc.jularr.core.app.media.CardMark
import de.juloc.jularr.core.app.media.CoverFact
import de.juloc.jularr.core.app.media.CoverUnits
import de.juloc.jularr.core.app.media.TagPlace
import de.juloc.jularr.core.app.media.availabilityTag

/** What every cover of the account shares: the units asked for, the favourites and the tap on a heart. */
internal class Covers(
    val units: Map<Long, CoverUnits> = emptyMap(),
    val favourites: Map<Long, Boolean> = emptyMap(),
    val canRemember: Boolean = false,
    val tap: (Long) -> Unit = {},
    val see: (List<CoverFact>) -> Unit = {},
)

internal val LocalCovers = compositionLocalOf { Covers() }

/** How one card shows its title; [units] are those its list brought, which count before asked ones. */
internal data class CoverLook(val workId: Long, val tag: TagPlace, val heart: Boolean = true, val units: CoverUnits? = null)

/** A page tells which titles it shows, once per list. */
@Composable
internal fun SeeCovers(titles: List<CoverFact>) {
    val see = LocalCovers.current.see
    LaunchedEffect(titles) { see(titles) }
}

/** The tag of a cover; a request's own mark wins over it. */
@Composable
internal fun coverTag(look: CoverLook?, mark: CardMark): AvailabilityTag {
    if (look == null || mark.onCover) return AvailabilityTag.None
    return availabilityTag(look.units ?: LocalCovers.current.units[look.workId], look.tag)
}

/** Marks about a request stay on the cover; the languages stand under it and the download arrow is gone. */
internal val CardMark.onCover: Boolean
    get() = when (this) {
        CardMark.None, CardMark.Download, is CardMark.Audio, is CardMark.Subtitles -> false
        CardMark.Requested, CardMark.Searching, is CardMark.Downloading, CardMark.Ready, is CardMark.Missing -> true
    }

@Composable
internal fun tagText(tag: AvailabilityTag): String? = when (tag) {
    AvailabilityTag.None -> null
    AvailabilityTag.Available -> phoneString(R.string.mobile_cover_available)
    is AvailabilityTag.Count -> phoneString(R.string.mobile_cover_count, tag.have, tag.of)
}

/** The pill "Verfügbar" or "6 / 12"; the card reads it out. Its letters keep their size, or a large system font pushes them under the heart. */
@Composable
internal fun TagPill(tag: AvailabilityTag, modifier: Modifier = Modifier) {
    val text = tagText(tag) ?: return
    val (fill, ink) = if (tag is AvailabilityTag.Count) CoverColors.Partly to CoverColors.OnPartly else CoverColors.There to CoverColors.OnThere
    val size = with(LocalDensity.current) { 11.dp.toSp() }
    Text(
        text, color = ink, fontSize = size, lineHeight = size * 1.2f, fontWeight = FontWeight.SemiBold, maxLines = 1, softWrap = false,
        modifier = modifier.height(22.dp).clip(CircleShape).background(fill).padding(horizontal = 5.dp)
            .wrapContentHeight(Alignment.CenterVertically),
    )
}

/** A round heart in a 48 dp target whose top right corner is the cover's; beside a cover it stands without its glass. */
@Composable
internal fun CoverHeart(workId: Long, title: String, modifier: Modifier = Modifier, onPicture: Boolean = true) {
    val covers = LocalCovers.current
    if (!covers.canRemember) return
    val on = covers.favourites[workId] == true
    val label = phoneString(if (on) R.string.mobile_menu_favorite_remove else R.string.mobile_menu_favorite_add) + ", " + title
    Box(
        modifier.size(48.dp)
            .clickable(
                remember { MutableInteractionSource() }, ripple(bounded = false, radius = 20.dp), role = Role.Button,
            ) { covers.tap(workId) }
            .semantics { contentDescription = label },
        contentAlignment = Alignment.TopEnd,
    ) {
        Box(
            Modifier.padding(top = 6.dp, end = 4.dp).size(30.dp).then(
                if (onPicture) Modifier.clip(CircleShape).background(CoverColors.Glass).border(1.dp, CoverColors.GlassEdge, CircleShape)
                else Modifier,
            ),
            contentAlignment = Alignment.Center,
        ) {
            Icon(
                if (on) PhoneIcons.HeartFilled else PhoneIcons.Heart, contentDescription = null,
                tint = when {
                    on && !onPicture && Phone.colors.light -> CoverColors.FavouriteOnLight
                    on -> CoverColors.Favourite
                    onPicture -> Color.White
                    else -> Phone.colors.muted
                },
                modifier = Modifier.size(if (onPicture) 17.dp else 21.dp),
            )
        }
    }
}
