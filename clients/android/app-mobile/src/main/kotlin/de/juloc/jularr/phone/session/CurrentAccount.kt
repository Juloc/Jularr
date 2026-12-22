package de.juloc.jularr.phone.session

import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import de.juloc.jularr.core.api.DeviceTokenStore
import de.juloc.jularr.core.api.catalog.HttpTvCatalogV1Client
import de.juloc.jularr.core.api.catalog.TvCatalogV1Client
import de.juloc.jularr.core.api.playback.HttpTvPlaybackV1Client
import de.juloc.jularr.core.api.playback.TvPlaybackV1Client
import de.juloc.jularr.core.api.playbackextras.HttpTvV1PlaybackExtrasClient
import de.juloc.jularr.core.api.playbackextras.TvV1PlaybackExtrasClient
import de.juloc.jularr.core.api.profile.HttpTvV1ProfileClient
import de.juloc.jularr.core.api.profile.TvV1ProfileClient
import de.juloc.jularr.core.model.InstanceCapabilities

/**
 * What is alive for the current account: its clients, which share one token store, and what the server said about it.
 * A switch of the account builds a new one.
 */
internal class CurrentAccount(val origin: String, val accountKey: String, val tokens: DeviceTokenStore) {
    val catalog: TvCatalogV1Client = HttpTvCatalogV1Client(origin, tokens)
    val playback: TvPlaybackV1Client = HttpTvPlaybackV1Client(origin, tokens)
    val playbackExtras: TvV1PlaybackExtrasClient = HttpTvV1PlaybackExtrasClient(origin, tokens)
    val profile: TvV1ProfileClient = HttpTvV1ProfileClient(origin, tokens)

    /** Null until the server, or the last start, told what this account may do. */
    var capabilities by mutableStateOf<InstanceCapabilities?>(null)

    /** Empty until the server told the account's name. */
    var name by mutableStateOf("")

    /** The place among the accounts of this phone, for the colour of its circle. */
    var colorIndex by mutableStateOf(0)
}
