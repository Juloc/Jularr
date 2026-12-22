package de.juloc.jularr.tv.settings

import androidx.activity.compose.BackHandler
import androidx.compose.foundation.background
import androidx.compose.foundation.focusable
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.remember
import androidx.compose.runtime.withFrameNanos
import androidx.compose.ui.Modifier
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.unit.dp
import androidx.tv.material3.MaterialTheme
import androidx.tv.material3.Text
import de.juloc.jularr.tv.R
import de.juloc.jularr.tv.tvString

private const val FOLDER = "licenses"

/** The licence texts the app carries in its assets; the remote scrolls them paragraph by paragraph. BACK closes. */
@Composable
internal fun LicencesScreen(onClose: () -> Unit) {
    val context = LocalContext.current
    val paragraphs = remember {
        context.assets.list(FOLDER).orEmpty().sorted().flatMap { file ->
            context.assets.open("$FOLDER/$file").bufferedReader().use { it.readText() }.split(Regex("\\r?\\n\\s*\\r?\\n"))
        }.filter { it.isNotBlank() }
    }
    val first = remember { FocusRequester() }
    BackHandler(onBack = onClose)
    LaunchedEffect(Unit) {
        withFrameNanos { }
        runCatching { first.requestFocus() }
    }
    val scheme = MaterialTheme.colorScheme
    Column(Modifier.fillMaxSize().background(scheme.background).padding(horizontal = 48.dp, vertical = 28.dp)) {
        Text(tvString(R.string.tv_settings_licences), color = scheme.onSurface, fontSize = SettingsDimens.TitleSize)
        LazyColumn(Modifier.padding(top = SettingsDimens.ListTop)) {
            items(paragraphs.size) { index ->
                Text(
                    paragraphs[index],
                    color = scheme.onSurfaceVariant,
                    fontSize = SettingsDimens.Body,
                    modifier = Modifier.then(if (index == 0) Modifier.focusRequester(first) else Modifier).focusable().padding(vertical = 5.dp),
                )
            }
        }
    }
}
