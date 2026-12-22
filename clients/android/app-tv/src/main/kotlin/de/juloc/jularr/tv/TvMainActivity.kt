package de.juloc.jularr.tv

import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.compose.runtime.SideEffect
import androidx.compose.runtime.remember
import androidx.compose.ui.graphics.toArgb
import androidx.core.graphics.drawable.toDrawable
import androidx.lifecycle.lifecycleScope
import de.juloc.jularr.tv.account.AccountReturn
import de.juloc.jularr.tv.home.HOME_SNAPSHOT_FOLDER
import de.juloc.jularr.tv.home.HomeSnapshotStore
import de.juloc.jularr.tv.settings.ThemeChoice
import kotlinx.coroutines.Dispatchers
import java.io.File

/**
 * The clean-start entry point starts with device pairing, not the legacy cookie login.
 * The original Compose screens and Media3 player are routed through the active V1 catalog host.
 */
class TvMainActivity : ComponentActivity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)

        val settings = TvServerSettings(applicationContext)
        val sessionStore = TvSessionStore(applicationContext)
        val deviceSession = TvV1DeviceSession(sessionStore)
        val capabilityStore = TvCapabilitiesStore(TvJsonFiles(File(filesDir, "capabilities")))
        val startup = TvStartup(
            lifecycleScope, Dispatchers.IO, applicationContext, settings, deviceSession, capabilityStore,
            HomeSnapshotStore(TvJsonFiles(File(cacheDir, HOME_SNAPSHOT_FOLDER))),
        )
        val accountReturn = AccountReturn()
        val firstDraw = TvFirstDraw(findViewById(android.R.id.content))
        TvTexts.restore(applicationContext)
        TvMenu.restore(applicationContext)
        ThemeChoice.restore(applicationContext)

        setContent {
            // The window behind the pages has their colour, so nothing flashes dark in light mode.
            val page = if (ThemeChoice.theme.light) TvPalette.LightBackground else TvPalette.Background
            SideEffect { window.setBackgroundDrawable(page.toArgb().toDrawable()) }
            JularrTvTheme {
                TvV1EntryHost(settings, deviceSession, capabilityStore, startup, firstDraw) {
                        origin, capabilities, onExpired, onSignOut, onChangeServer, onSwitchAccount ->
                    TvV1CatalogHost(
                        origin, capabilities, deviceSession, onExpired,
                        onSignOut, onChangeServer, onSwitchAccount, accountReturn,
                        homeSnapshot = remember { startup.consumeHomeSnapshot() },
                    )
                }
            }
        }
    }
}
