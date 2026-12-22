package de.juloc.jularr

import android.app.Application
import androidx.work.Configuration

/**
 * WorkManager is set up when something first asks for it, not on every start (its initializer is removed in the manifest):
 * only downloads use it, and nothing before the first picture should wait for them.
 */
class JularrApplication : Application(), Configuration.Provider {
    override val workManagerConfiguration: Configuration
        get() = Configuration.Builder().build()
}
