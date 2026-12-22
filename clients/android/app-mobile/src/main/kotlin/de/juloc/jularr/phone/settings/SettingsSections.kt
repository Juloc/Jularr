package de.juloc.jularr.phone.settings

import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import de.juloc.jularr.phone.nav.SettingsSection
import de.juloc.jularr.phone.session.CurrentAccount

/** One page under Settings. */
@Composable
internal fun SettingsSectionPage(
    account: CurrentAccount,
    section: SettingsSection,
    onBack: () -> Unit,
    onOpen: (SettingsSection) -> Unit,
    onTitle: (Long) -> Unit,
    onSignOut: () -> Unit,
) {
    val model = account.pages.settings()
    // After the process was ended the page comes back without the first page having loaded anything.
    LaunchedEffect(model) { if (model.preferences.value == null || model.sessions.value == null) model.load() }
    when (section) {
        SettingsSection.APPEARANCE -> AppearancePage(onBack)
        SettingsSection.PLAYBACK -> PlaybackPage(model, onBack)
        SettingsSection.LANGUAGES -> LanguagesPage(model, onBack)
        SettingsSection.DEVICES -> DevicesPage(model, onBack, onSignOut)
        SettingsSection.STATISTICS -> StatisticsPage(account.pages.statistics(), onBack, onTitle)
        SettingsSection.UPDATES -> UpdatesPage(account.origin, onBack) { onOpen(SettingsSection.LICENCES) }
        SettingsSection.LICENCES -> LicencesPage(onBack)
    }
}
