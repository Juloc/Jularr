package de.juloc.jularr.tv.person

import androidx.compose.foundation.ExperimentalFoundationApi
import androidx.compose.foundation.background
import androidx.compose.foundation.gestures.LocalBringIntoViewSpec
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.runtime.withFrameNanos
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.tv.material3.MaterialTheme
import androidx.tv.material3.Text
import de.juloc.jularr.core.api.AppApiException
import de.juloc.jularr.core.api.catalog.TvCatalogV1Client
import de.juloc.jularr.tv.R
import de.juloc.jularr.tv.TvArtwork
import de.juloc.jularr.tv.TvFocusMemory
import de.juloc.jularr.tv.TvLanguages
import de.juloc.jularr.tv.TvLoadingCircle
import de.juloc.jularr.tv.TvPill
import de.juloc.jularr.tv.TvPillKind
import de.juloc.jularr.tv.details.DetailsPosterRow
import de.juloc.jularr.tv.home.HomeDimens
import de.juloc.jularr.tv.home.NoAutomaticScroll
import de.juloc.jularr.tv.tryFocus
import de.juloc.jularr.tv.tvScrollTo
import de.juloc.jularr.tv.tvString
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.launch

/** The focus memory's name for a person's page. */
internal fun personMemory(personId: Long): String = "person:$personId"

/**
 * A person: round picture, name and the two rows of their titles. [cache] keeps what was loaded, so coming back from a title shows
 * the page at once, with the remote on the card that opened it.
 */
@Composable
internal fun PersonRoute(
    api: TvCatalogV1Client,
    personId: Long,
    roleId: Int?,
    cache: MutableMap<Long, PersonData>,
    languages: suspend () -> TvLanguages?,
    serverOrigin: String,
    requestHeaders: Map<String, String>,
    focusMemory: TvFocusMemory,
    onOpenWork: (Long) -> Unit,
    onUnauthorized: () -> Unit,
) {
    var data by remember(personId) { mutableStateOf(cache[personId]) }
    var failed by remember(personId) { mutableStateOf(false) }
    var attempt by remember(personId) { mutableStateOf(0) }
    LaunchedEffect(personId, attempt) {
        if (data?.rows != null) return@LaunchedEffect
        failed = false
        try {
            loadPerson(api, personId, {
                try { languages() } catch (cancel: CancellationException) { throw cancel } catch (_: Exception) { null }
            }) { part ->
                data = part
                if (part.rows != null) cache[personId] = part
            }
        } catch (cancel: CancellationException) {
            throw cancel
        } catch (failure: AppApiException) {
            if (failure.statusCode == 401) onUnauthorized() else failed = true
        } catch (_: Exception) {
            failed = true
        }
    }
    val loaded = data
    val rows = loaded?.rows
    Box(Modifier.fillMaxSize().background(MaterialTheme.colorScheme.background)) {
        if (loaded != null && rows != null) {
            PersonScreen(loaded, rows, roleId, serverOrigin, requestHeaders, focusMemory, personMemory(personId), onOpenWork)
        } else {
            Column(Modifier.fillMaxSize()) {
                if (loaded != null) PersonHead(loaded, roleId, serverOrigin, requestHeaders)
                PersonWait(failed, underHead = loaded != null) { attempt++ }
            }
        }
    }
}

/** What stands in place of the titles: the wait, or that they did not come and a button to ask again. */
@Composable
private fun PersonWait(failed: Boolean, underHead: Boolean, onRetry: () -> Unit) {
    if (!failed) {
        Box(Modifier.fillMaxSize(), contentAlignment = if (underHead) Alignment.TopCenter else Alignment.Center) {
            TvLoadingCircle(MaterialTheme.colorScheme.onSurface)
        }
        return
    }
    val retry = remember { FocusRequester() }
    LaunchedEffect(Unit) {
        repeat(FOCUS_FRAMES) {
            withFrameNanos { }
            if (retry.tryFocus()) return@LaunchedEffect
        }
    }
    Column(Modifier.padding(start = HomeDimens.ContentStart, top = if (underHead) 0.dp else HeadTop), verticalArrangement = Arrangement.spacedBy(16.dp)) {
        Text(tvString(if (underHead) R.string.tv_person_titles_unreachable else R.string.tv_person_unreachable), color = MaterialTheme.colorScheme.onSurfaceVariant)
        TvPill(tvString(R.string.tv_action_retry), onRetry, Modifier.focusRequester(retry), kind = TvPillKind.Button)
    }
}

private val HeadHeight = 235.dp
private val HeadTop = 42.dp
private val PictureSize = 120.dp
private val PictureGap = 28.dp
private val SectionTop = 16.dp
private val EndSpace = 270.dp
private const val FOCUS_FRAMES = 10

@OptIn(ExperimentalFoundationApi::class)
@Composable
private fun PersonScreen(
    data: PersonData,
    rows: PersonRows,
    roleId: Int?,
    serverOrigin: String,
    requestHeaders: Map<String, String>,
    focusMemory: TvFocusMemory,
    memory: String,
    onOpenWork: (Long) -> Unit,
) {
    var restoring by remember(memory) { mutableStateOf(focusMemory.recall(memory)) }
    val first = remember { FocusRequester() }
    val listState = rememberLazyListState()
    val scope = rememberCoroutineScope()
    val sectionTop = with(LocalDensity.current) { SectionTop.roundToPx() }
    val sections = buildList {
        if (rows.inLibrary.isNotEmpty()) add(tvString(R.string.tv_person_in_library) to rows.inLibrary)
        if (rows.more.isNotEmpty()) add(tvString(R.string.tv_person_more) to rows.more)
    }
    LaunchedEffect(Unit) {
        if (restoring != null) return@LaunchedEffect
        repeat(FOCUS_FRAMES) {
            withFrameNanos { }
            if (first.tryFocus()) return@LaunchedEffect
        }
    }
    CompositionLocalProvider(LocalBringIntoViewSpec provides NoAutomaticScroll) {
        LazyColumn(state = listState, modifier = Modifier.fillMaxSize(), contentPadding = PaddingValues(bottom = EndSpace)) {
            item(key = "head") { PersonHead(data, roleId, serverOrigin, requestHeaders) }
            sections.forEachIndexed { index, (title, entries) ->
                item(key = title) {
                    Box(Modifier.padding(bottom = HomeDimens.RowSpacing)) {
                        Column {
                            DetailsPosterRow(
                                title, entries, restoring?.takeIf { key -> entries.any { it.key == key } }, if (index == 0) first else null,
                                serverOrigin, requestHeaders,
                                onRestored = { restoring = null },
                                onFocused = { key ->
                                    focusMemory.remember(memory, key)
                                    // The first row keeps the head above it; a lower one comes to the top.
                                    scope.launch {
                                        if (index == 0) listState.tvScrollTo(0)
                                        else listState.tvScrollTo(index + 1, -sectionTop)
                                    }
                                },
                                onOpen = { key -> onOpenWork(key.removePrefix("work:").toLong()) },
                                start = HomeDimens.ContentStart,
                            )
                        }
                    }
                }
            }
        }
    }
}

@Composable
private fun PersonHead(data: PersonData, roleId: Int?, serverOrigin: String, requestHeaders: Map<String, String>) {
    val scheme = MaterialTheme.colorScheme
    val owned = data.rows?.inLibrary?.size ?: 0
    val role = personRoleText(roleId)?.let { tvString(it) }
    val count = when (owned) {
        0 -> null
        1 -> tvString(R.string.tv_person_title_in_library)
        else -> tvString(R.string.tv_person_titles_in_library, owned)
    }
    Row(
        Modifier.fillMaxWidth().height(HeadHeight).padding(start = HomeDimens.ContentStart, end = HomeDimens.EdgeEnd, top = HeadTop),
        horizontalArrangement = Arrangement.spacedBy(PictureGap),
    ) {
        TvArtwork(data.person.imageUrl, serverOrigin, requestHeaders, data.person.name, Modifier.size(PictureSize).clip(CircleShape))
        Column(verticalArrangement = Arrangement.spacedBy(HomeDimens.HeroMetaGap)) {
            Text(
                data.person.name, color = scheme.onSurface, fontSize = HomeDimens.HeroTitleSize, lineHeight = HomeDimens.HeroTitleLine,
                fontWeight = FontWeight.Medium, maxLines = 2, overflow = TextOverflow.Ellipsis,
            )
            Row(horizontalArrangement = Arrangement.spacedBy(HomeDimens.HeroMetaSpacing), verticalAlignment = Alignment.CenterVertically) {
                listOfNotNull(role, count).forEach { Text(it, color = scheme.onSurfaceVariant, fontSize = HomeDimens.HeroMetaSize) }
            }
        }
    }
}
