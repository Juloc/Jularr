package de.juloc.jularr.tv

import de.juloc.jularr.core.api.AppApiException
import de.juloc.jularr.core.api.catalog.TvCatalogV1Client
import de.juloc.jularr.core.api.catalog.TvDiscoverScopeV1
import de.juloc.jularr.core.api.catalog.TvDiscoverShelfV1
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.async
import kotlinx.coroutines.awaitAll
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.sync.Semaphore
import kotlinx.coroutines.sync.withPermit
import kotlinx.coroutines.withTimeoutOrNull

/** The trending ranking: always loaded, because the Top 10 is made of it. */
internal const val FEED_TRENDING = 1

/** What the provider flow found; [failed] holds the keys of feeds whose provider did not answer, so the caller can keep what it knew. */
internal data class TvV1HomeDiscoverResult(val feeds: List<TvV1HomeVideoFeed>, val failed: Set<String> = emptySet())

/**
 * Recreates the Web Home recommendation feed from existing clean-start V1
 * Discover APIs. Scope/feed IDs are never substituted with another media type.
 *
 * Local shelves render immediately. Only missing video-scope feed pairs are
 * queried from the external provider, concurrently but with a firm limit.
 * Provider outages never hide Continue Watching, local library or favourites.
 */
internal class TvV1HomeDiscoverFlow(
    private val catalog: TvCatalogV1Client,
    private val providerTimeoutMs: Long = 8_000L,
    private val providerConcurrency: Int = 4,
) {
    init {
        require(providerTimeoutMs in 1L..30_000L)
        require(providerConcurrency in 1..8)
    }

    /**
     * [wanted] holds the server's discover rows (scope slug, feed); without it the app's own four feeds per video type.
     * The trending feed of every scope is loaded either way.
     */
    suspend fun load(
        wanted: List<Pair<String, Int>>? = null,
        onUpdate: suspend (List<TvV1HomeVideoFeed>) -> Unit,
    ): TvV1HomeDiscoverResult {
        val chosen = wanted?.toSet()
        val allowed: (TvDiscoverScopeV1, Int) -> Boolean =
            if (chosen == null) { _, feed -> feed in 1..4 }
            else { scope, feed -> feed == FEED_TRENDING || (scope.slug to feed) in chosen }
        val scopes = catalog.discoverScopes().filter {
            it.mediaTypeId == 1 || it.mediaTypeId == 2
        }
        if (scopes.isEmpty()) {
            onUpdate(emptyList())
            return TvV1HomeDiscoverResult(emptyList())
        }
        val cached = optionalProviderRead { catalog.discoverShelves() } ?: emptyList()
        val initial = tvV1HomeVideoFeeds(scopes, cached, allowed)
        onUpdate(initial)

        // An existing complete shelf is authoritative even when one item has
        // no WorkId: only provider-compatible, missing pairs are fetched.
        val available = initial.map { it.key }.toSet()
        val missing = scopes
            .filter { it.isCatalog || it.mediaSubtypeId == null }
            .flatMap { scope ->
                scope.feeds.filter { allowed(scope, it) }.distinct().map { feed -> scope to feed }
            }
            .distinctBy { (scope, feed) -> scope.slug to feed }
            .filterNot { (scope, feed) -> "${scope.slug}:$feed" in available }

        if (missing.isEmpty()) return TvV1HomeDiscoverResult(initial)
        val limit = Semaphore(providerConcurrency)
        val answers = coroutineScope {
            missing.map { (scope, feed) ->
                async {
                    limit.withPermit {
                        // Catalog scopes such as Anime use namespace/externalId,
                        // never a generic TMDB request or fabricated media WorkId.
                        if (scope.isCatalog) {
                            val entries = optionalProviderRead {
                                withTimeoutOrNull(providerTimeoutMs) {
                                    catalog.discoverCatalogFeed(
                                        scope.mediaTypeId, feed, scope.mediaSubtypeId,
                                    )
                                }
                            }
                            ProviderAnswer("${scope.slug}:$feed", entries?.takeIf { it.isNotEmpty() }?.let {
                                TvDiscoverShelfV1(
                                    scopeSlug = scope.slug,
                                    discoverFeedTypeId = feed,
                                    items = emptyList(),
                                    catalogItems = it,
                                )
                            }, failed = entries == null)
                        } else {
                            val items = optionalProviderRead {
                                withTimeoutOrNull(providerTimeoutMs) {
                                    catalog.discoverFeed(scope.mediaTypeId, feed)
                                }
                            }
                            ProviderAnswer("${scope.slug}:$feed", items?.takeIf { it.isNotEmpty() }?.let {
                                TvDiscoverShelfV1(
                                    scopeSlug = scope.slug,
                                    discoverFeedTypeId = feed,
                                    items = it,
                                    catalogItems = emptyList(),
                                )
                            }, failed = items == null)
                        }
                    }
                }
            }.awaitAll()
        }
        val extra = answers.mapNotNull { it.shelf }
        // An empty/malformed cached pair must not shadow a valid provider answer
        // for the same scope/feed. Keep unaffected cached rows authoritative.
        val merged = cached.filterNot { old ->
            extra.any {
                it.scopeSlug == old.scopeSlug &&
                    it.discoverFeedTypeId == old.discoverFeedTypeId
            }
        } + extra
        val complete = tvV1HomeVideoFeeds(scopes, merged, allowed)
        onUpdate(complete)
        return TvV1HomeDiscoverResult(complete, answers.filter { it.failed }.map { it.key }.toSet())
    }

    private class ProviderAnswer(val key: String, val shelf: TvDiscoverShelfV1?, val failed: Boolean)

    /** The answer, or null when the provider did not answer in time or at all; a revoked device still propagates. */
    private suspend fun <T> optionalProviderRead(block: suspend () -> List<T>?): List<T>? =
        try {
            block()
        } catch (cancel: CancellationException) {
            throw cancel
        } catch (failure: AppApiException) {
            if (failure.statusCode == 401) throw failure
            null
        } catch (_: Exception) {
            null
        }
}
