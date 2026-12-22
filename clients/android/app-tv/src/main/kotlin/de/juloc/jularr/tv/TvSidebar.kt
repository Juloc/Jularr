package de.juloc.jularr.tv

import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.core.animateDpAsState
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.spring
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.foundation.background
import androidx.compose.foundation.focusGroup
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.wrapContentWidth
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.outlined.AccountCircle
import androidx.compose.material.icons.outlined.BookmarkBorder
import androidx.compose.material.icons.outlined.Home
import androidx.compose.material.icons.outlined.Search
import androidx.compose.material.icons.outlined.Tune
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.focus.focusRestorer
import androidx.compose.ui.focus.onFocusChanged
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.StrokeJoin
import androidx.compose.ui.graphics.vector.PathParser
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.zIndex
import androidx.tv.material3.Icon
import androidx.tv.material3.MaterialTheme
import androidx.tv.material3.Text
import de.juloc.jularr.tv.account.avatarLetter

private data class TvSidebarItem(
    val route: TvRoute,
    val labelRes: Int,
    val icon: ImageVector,
    val memoryKey: String,
)

/** Three books on a shelf, the last one leaning, drawn like the approved picture; Material has no such icon. */
private val LibraryBooksIcon: ImageVector = ImageVector.Builder("LibraryBooks", 24.dp, 24.dp, 24f, 24f).apply {
    listOf("M5 4h2a1 1 0 0 1 1 1v14a1 1 0 0 1-1 1H5a1 1 0 0 1-1-1V5a1 1 0 0 1 1-1z", "M11 4h2a1 1 0 0 1 1 1v14a1 1 0 0 1-1 1h-2a1 1 0 0 1-1-1V5a1 1 0 0 1 1-1z", "M16.5 5.5l3.5 14")
        .forEach { path ->
            addPath(
                pathData = PathParser().parsePathString(path).toNodes(),
                stroke = SolidColor(Color.Black),
                strokeLineWidth = 2f,
                strokeLineCap = StrokeCap.Round,
                strokeLineJoin = StrokeJoin.Round,
            )
        }
}.build()

// Every entry the app can draw. Which of them show, and in which order, is the server's (TvMenu).
private val sidebarItems = listOf(
    TvSidebarItem(TvRoute.Search, R.string.tv_sidebar_search, Icons.Outlined.Search, "search"),
    TvSidebarItem(TvRoute.Home, R.string.tv_sidebar_home, Icons.Outlined.Home, "home"),
    TvSidebarItem(TvRoute.Library, R.string.tv_library_title, LibraryBooksIcon, "library"),
    TvSidebarItem(TvRoute.Watchlist, R.string.tv_sidebar_watchlist, Icons.Outlined.BookmarkBorder, "watchlist"),
    TvSidebarItem(TvRoute.ProfileSelect, R.string.tv_rail_account_switch, Icons.Outlined.AccountCircle, "profile_select"),
    TvSidebarItem(TvRoute.Settings, R.string.tv_sidebar_settings, Icons.Outlined.Tune, "settings"),
).associateBy { it.route }

/** Width the rail takes from the layout; when focused it widens over the content instead of pushing it. */
internal val TvRailWidth = 60.dp
private val TvRailExpandedWidth = 236.dp
/** The round slot of one entry; icons sit in its middle, so they stay on one axis whether the rail is open or not. */
private val RailSlot = 36.dp
private val RailPadding = (TvRailWidth - RailSlot) / 2
private val RailGap = 14.dp
private const val SOFT_FILL = 0.12f
private val AccountCircleSize = 28.dp
private val AccountLetterSize = 13.sp

/**
 * A slim icon rail like the system launcher's: icons only while browsing, labels only while the remote is in it. The pages stand
 * in the middle, the account at the bottom as a circle with its first letter.
 */
@Composable
fun TvSidebar(
    /** The page the rail marks; null on a page that is not in the rail. */
    selected: TvRoute?,
    focusMemory: TvFocusMemory,
    onSelect: (TvRoute) -> Unit,
    accountName: String? = null,
    accountColor: Color = TvPalette.accountColor(0),
) {
    var expanded by remember { mutableStateOf(false) }
    // Entering the rail lands on the current page (then on whatever was last focused in it), not the nearest icon.
    val current = remember { FocusRequester() }
    val width by animateDpAsState(if (expanded) TvRailExpandedWidth else TvRailWidth, tvMotion(spring()), label = "rail")
    val background = MaterialTheme.colorScheme.background
    Box(
        modifier = Modifier
            .fillMaxHeight()
            .width(TvRailWidth)
            .wrapContentWidth(Alignment.Start, unbounded = true)
            .zIndex(1f),
    ) {
        // While open, the rail dims the page behind it with a soft fade instead of a hard panel edge.
        val scrim by animateFloatAsState(if (expanded) 1f else 0f, tvMotion(spring()), label = "rail-scrim")
        Box(
            Modifier.fillMaxHeight().width(TvRailExpandedWidth * 2.2f).graphicsLayer { alpha = scrim }
                .background(Brush.horizontalGradient(0f to background, 0.45f to background, 0.75f to background.copy(alpha = 0.8f), 1f to Color.Transparent)),
        )
        Column(
            modifier = Modifier
                .fillMaxHeight()
                .width(width)
                .background(background)
                .onFocusChanged { expanded = it.hasFocus }
                .focusRestorer(current)
                .focusGroup()
                .padding(horizontal = RailPadding, vertical = 24.dp),
            verticalArrangement = Arrangement.spacedBy(RailGap),
        ) {
            Spacer(Modifier.weight(1f))
            val layout = TvMenu.layout
            val entries = (layout.main + layout.footer).mapNotNull(sidebarItems::get)
            val (account, pages) = entries.partition { it.route == TvRoute.ProfileSelect }
            // On a page that is not in the rail, entering it lands on Home.
            val landing = selected ?: TvRoute.Home
            pages.forEach { TvSidebarLink(it, selected, expanded, current, focusMemory, onSelect, landing = it.route == landing) }
            Spacer(Modifier.weight(1f))
            account.forEach { TvSidebarLink(it, selected, expanded, current, focusMemory, onSelect, accountName?.let(::avatarLetter), accountColor, landing = it.route == selected) }
        }
    }
}

@Composable
private fun TvSidebarLink(
    item: TvSidebarItem,
    selected: TvRoute?,
    expanded: Boolean,
    current: FocusRequester,
    focusMemory: TvFocusMemory,
    onSelect: (TvRoute) -> Unit,
    /** The account's first letter; drawn in its circle instead of the icon. */
    letter: String? = null,
    letterColor: Color = Color.Transparent,
    landing: Boolean = false,
) {
    var focused by remember(item.route) { mutableStateOf(false) }
    val selectedHere = selected == item.route
    val scheme = MaterialTheme.colorScheme
    val content = when {
        focused -> scheme.inverseOnSurface
        selectedHere -> scheme.onSurface
        else -> scheme.onSurfaceVariant
    }
    val fill = when {
        focused -> scheme.inverseSurface
        selectedHere -> scheme.onSurface.copy(alpha = SOFT_FILL)
        else -> Color.Transparent
    }
    Row(
        modifier = Modifier
            .fillMaxWidth()
            .height(RailSlot)
            .then(if (landing) Modifier.focusRequester(current) else Modifier)
            // Observe focus before the focus target that selectable adds, or the change is never seen.
            .onFocusChanged {
                focused = it.isFocused
                if (it.isFocused) focusMemory.remember("sidebar", item.memoryKey)
            }
            .clip(CircleShape)
            .background(fill)
            .selectable(selected = selectedHere, interactionSource = null, indication = null, onClick = { onSelect(item.route) }),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Box(Modifier.size(RailSlot), contentAlignment = Alignment.Center) {
            if (letter.isNullOrEmpty()) {
                Icon(item.icon, contentDescription = tvString(item.labelRes), tint = content, modifier = Modifier.size(TvPillSize.Icon))
            } else {
                Box(Modifier.size(AccountCircleSize).clip(CircleShape).background(letterColor), contentAlignment = Alignment.Center) {
                    Text(letter, color = TvPalette.OnSurface, style = tvCenteredStyle(AccountLetterSize))
                }
            }
        }
        AnimatedVisibility(visible = expanded, enter = fadeIn(tvMotion(spring())), exit = fadeOut(tvMotion(spring()))) {
            Text(tvString(item.labelRes), color = content, style = tvCenteredStyle(TvPillSize.TextSize), maxLines = 1, modifier = Modifier.padding(start = 2.dp, end = 16.dp))
        }
    }
}
