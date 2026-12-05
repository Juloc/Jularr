package de.juloc.jularr.tv

import androidx.compose.foundation.layout.padding
import androidx.compose.ui.Alignment
import androidx.compose.runtime.setValue
import androidx.compose.runtime.remember
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.getValue
import androidx.compose.foundation.lazy.grid.rememberLazyGridState
import androidx.compose.foundation.lazy.grid.items
import androidx.compose.foundation.lazy.grid.LazyVerticalGrid
import androidx.compose.foundation.lazy.grid.GridCells
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import androidx.tv.material3.Button
import androidx.tv.material3.MaterialTheme
import androidx.tv.material3.Text
import de.juloc.jularr.core.api.catalog.TvPersonV1
import de.juloc.jularr.core.api.catalog.TvWorkCardV1
import de.juloc.jularr.core.api.catalog.TvWorkCreditV1

/** These numeric person roles are defined by the backend's Media/PersonRole enum. */
internal fun tvV1RoleName(roleId: Int): String = when (roleId) {
    1 -> "Schauspiel"
    2 -> "Gastrolle"
    3 -> "Regie"
    4 -> "Drehbuch"
    5 -> "Musik"
    6 -> "Idee"
    7 -> "Autor"
    8 -> "Illustration"
    9 -> "Kunst"
    10 -> "Entwicklung"
    11 -> "Sprecher"
    12 -> "Übersetzung"
    else -> "Mitwirkung (Rolle $roleId)"
}

@Composable
internal fun TvV1CreditsScreen(
    title: String,
    credits: List<TvWorkCreditV1>,
    loading: Boolean,
    error: String?,
    serverOrigin: String,
    requestHeaders: Map<String, String>,
    onPerson: (Long) -> Unit,
    onRetry: () -> Unit,
    onBack: () -> Unit,
) {
    TvCenteredPanel("Mitwirkende", title) {
        if (error != null) Text(error, color = MaterialTheme.colorScheme.error)
        if (loading) Text(tvString(R.string.tv_credits_loading))
        if (!loading && error == null && credits.isEmpty()) Text(tvString(R.string.tv_credits_empty))
        LazyColumn(verticalArrangement = Arrangement.spacedBy(8.dp)) {
            items(credits, key = { "${it.personId}:${it.personRoleId}:${it.credit.orEmpty()}" }) { credit ->
                Button(onClick = { onPerson(credit.personId) }, modifier = Modifier.fillMaxWidth()) {
                    Row(horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                        if (!credit.imageUrl.isNullOrBlank()) {
                            TvArtwork(
                                url = credit.imageUrl,
                                serverOrigin = serverOrigin,
                                requestHeaders = requestHeaders,
                                contentDescription = credit.name,
                                modifier = Modifier.width(48.dp).height(64.dp),
                            )
                        }
                        Column {
                            Text(credit.name, style = MaterialTheme.typography.titleMedium)
                            Text(
                                listOfNotNull(tvV1RoleName(credit.personRoleId), credit.credit)
                                    .joinToString(" · "),
                                style = MaterialTheme.typography.bodySmall,
                            )
                        }
                    }
                }
            }
        }
        if (error != null) Button(onClick = onRetry) { Text(tvString(R.string.tv_action_retry)) }
        Button(onClick = onBack) { Text(tvString(R.string.tv_credits_back)) }
    }
}

@Composable
internal fun TvV1PersonScreen(
    person: TvPersonV1?,
    works: List<TvWorkCardV1>,
    loading: Boolean,
    error: String?,
    serverOrigin: String,
    requestHeaders: Map<String, String>,
    onWork: (Long) -> Unit,
    onRetry: () -> Unit,
    onBack: () -> Unit,
    onLoadMore: (() -> Unit)? = null,
    loadingMore: Boolean = false,
    pagingError: String? = null,
) {
    // A person's films and series as the same poster wall as Favorites; the focused title shows at the top right.
    val gridState = rememberLazyGridState()
    var focusedTitle by remember { mutableStateOf<TvWorkCardV1?>(null) }
    TvGridLoadMoreNearEnd(gridState, if (loadingMore) null else onLoadMore)
    Column(
        Modifier.fillMaxSize().background(MaterialTheme.colorScheme.background).padding(start = 48.dp, top = 32.dp),
        verticalArrangement = Arrangement.spacedBy(12.dp),
    ) {
        Row(Modifier.fillMaxWidth().padding(end = 48.dp), verticalAlignment = Alignment.CenterVertically) {
            Text(person?.name.orEmpty(), style = MaterialTheme.typography.displaySmall, modifier = Modifier.weight(1f))
            focusedTitle?.let { work ->
                Column(horizontalAlignment = Alignment.End) {
                    Text(work.title, style = MaterialTheme.typography.titleLarge, maxLines = 1)
                    work.releaseYear?.let {
                        Text(it.toString(), style = MaterialTheme.typography.bodyMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
                    }
                }
            }
        }
        listOfNotNull(error, pagingError).forEach { Text(it, color = MaterialTheme.colorScheme.error) }
        if (error != null) Button(onClick = onRetry) { Text(tvString(R.string.tv_action_retry)) }
        if (!loading && error == null && works.isEmpty()) {
            Text(tvString(R.string.tv_person_no_local_works), color = MaterialTheme.colorScheme.onSurfaceVariant)
        }
        LazyVerticalGrid(
            columns = GridCells.Adaptive(112.dp),
            state = gridState,
            modifier = Modifier.weight(1f).fillMaxWidth(),
            contentPadding = PaddingValues(start = 4.dp, end = 48.dp, top = 12.dp, bottom = 96.dp),
            horizontalArrangement = Arrangement.spacedBy(TvCardSize.RowSpacing),
            verticalArrangement = Arrangement.spacedBy(24.dp),
        ) {
            items(works, key = { it.id }) { work ->
                TvPosterCard(
                    title = work.title,
                    imageUrl = work.posterUrl,
                    serverOrigin = serverOrigin,
                    requestHeaders = requestHeaders,
                    onClick = { onWork(work.id) },
                    fillWidth = true,
                    onFocused = { focusedTitle = work },
                )
            }
        }
    }
}
