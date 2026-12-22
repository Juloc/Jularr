package de.juloc.jularr.phone.settings

import androidx.compose.foundation.layout.padding
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.produceState
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import de.juloc.jularr.R
import de.juloc.jularr.phone.ui.PhoneCard
import de.juloc.jularr.phone.ui.phoneString
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

/** The licence texts the app is built with, from assets/licenses. */
@Composable
internal fun LicencesPage(onBack: () -> Unit) {
    val context = LocalContext.current
    val texts by produceState(emptyList<String>()) {
        value = withContext(Dispatchers.IO) {
            val assets = context.assets
            assets.list("licenses").orEmpty().sorted().map { name ->
                assets.open("licenses/$name").bufferedReader().use { it.readText() }
            }
        }
    }
    SettingsPage(phoneString(R.string.mobile_updates_licences), onBack) {
        texts.forEach { text ->
            PhoneCard { Text(text, Modifier.padding(horizontal = 16.dp, vertical = 9.dp), fontSize = 13.sp) }
        }
    }
}
