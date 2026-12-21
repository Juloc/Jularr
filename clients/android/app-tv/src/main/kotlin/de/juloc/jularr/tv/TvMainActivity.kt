package de.juloc.jularr.tv

import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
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
        TvTexts.restore(applicationContext)
        TvMenu.restore(applicationContext)
        TvLook.restore(applicationContext)

        setContent {
            JularrTvTheme {
                TvV1EntryHost(settings, deviceSession, capabilityStore) {
                        origin, capabilities, onExpired, onProfileChanged, onSignOut, onChangeServer, onSwitchAccount ->
                    TvV1CatalogHost(
                        origin, capabilities, deviceSession, onExpired,
                        onProfileChanged, onSignOut, onChangeServer, onSwitchAccount,
                    )
                }
            }
        }
    }
}
