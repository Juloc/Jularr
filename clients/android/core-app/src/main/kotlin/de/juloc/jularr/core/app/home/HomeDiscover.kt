package de.juloc.jularr.core.app.home

import de.juloc.jularr.core.api.AppApiException
import de.juloc.jularr.core.api.catalog.TvCatalogV1Client
import de.juloc.jularr.core.api.catalog.TvDiscoverScopeV1
import de.juloc.jularr.core.api.catalog.TvDiscoverShelfV1
import de.juloc.jularr.core.app.media.TitleFormat
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.async
import kotlinx.coroutines.awaitAll
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.sync.Semaphore
import kotlinx.coroutines.sync.withPermit
import kotlinx.coroutines.withTimeoutOrNull

/** What the providers gave; [failed] holds the keys of feeds that did not answer, so the caller can keep what it knew. */
data class DiscoverResult(val feeds: List<HomeFeed>, val failed: Set<String> = emptySet())

/**
 * The recommendation rows from the server's Discover: stored shelves first, then only the missing scope and feed pairs
 * from the provider, a few at a time. A provider outage never hides the library.
 */
class HomeDiscover(
    private val catalog: TvCatalogV1Client,
    private val providerTimeoutMs: Long = 8_000L,
    private val concurrency: Int = 4,
) {
    /** [wanted] holds the server's discover rows (scope slug, feed); the trending feed of every scope is loaded either way. */
    suspend fun load(wanted: List<Pair<String, Int>>, onUpdate: suspend (List<HomeFeed>) -> Unit): DiscoverResult {
        val chosen = wanted.toSet()
        val allowed = { scope: TvDiscoverScopeV1, feed: Int -> feed == HomeRows.FEED_TRENDING || (scope.slug to feed) in chosen }
        val scopes = catalog.discoverScopes().filter { it.mediaTypeId == 1 || it.mediaTypeId == 2 }
        if (scopes.isEmpty()) return DiscoverResult(emptyList()).also { onUpdate(emptyList()) }
        val cached = optional { catalog.discoverShelves() } ?: emptyList()
        val initial = homeFeeds(scopes, cached, allowed)
        onUpdate(initial)

        val available = initial.map { it.key }.toSet()
        val missing = scopes
            .filter { it.isCatalog || it.mediaSubtypeId == null }
            .flatMap { scope -> scope.feeds.filter { allowed(scope, it) }.map { feed -> scope to feed } }
            .distinctBy { (scope, feed) -> scope.slug to feed }
            .filterNot { (scope, feed) -> "${scope.slug}:$feed" in available }
        if (missing.isEmpty()) return DiscoverResult(initial)

        val limit = Semaphore(concurrency)
        val answers = coroutineScope {
            missing.map { (scope, feed) -> async { limit.withPermit { fetch(scope, feed) } } }.awaitAll()
        }
        val extra = answers.mapNotNull { it.shelf }
        val merged = cached.filterNot { old ->
            extra.any { it.scopeSlug == old.scopeSlug && it.discoverFeedTypeId == old.discoverFeedTypeId }
        } + extra
        val complete = homeFeeds(scopes, merged, allowed)
        onUpdate(complete)
        return DiscoverResult(complete, answers.filter { it.failed }.map { it.key }.toSet())
    }

    private class ProviderAnswer(val key: String, val shelf: TvDiscoverShelfV1?, val failed: Boolean)

    private suspend fun fetch(scope: TvDiscoverScopeV1, feed: Int): ProviderAnswer {
        val key = "${scope.slug}:$feed"
        if (scope.isCatalog) {
            val entries = optional {
                withTimeoutOrNull(providerTimeoutMs) { catalog.discoverCatalogFeed(scope.mediaTypeId, feed, scope.mediaSubtypeId) }
            }
            val shelf = entries?.takeIf { it.isNotEmpty() }?.let { TvDiscoverShelfV1(scope.slug, feed, emptyList(), it) }
            return ProviderAnswer(key, shelf, entries == null)
        }
        val items = optional { withTimeoutOrNull(providerTimeoutMs) { catalog.discoverFeed(scope.mediaTypeId, feed) } }
        val shelf = items?.takeIf { it.isNotEmpty() }?.let { TvDiscoverShelfV1(scope.slug, feed, it, emptyList()) }
        return ProviderAnswer(key, shelf, items == null)
    }

    /** The answer, or null when the provider did not answer in time or at all; a revoked device still passes on. */
    private suspend fun <T> optional(block: suspend () -> T?): T? = try {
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

private fun homeFeeds(
    scopes: List<TvDiscoverScopeV1>,
    shelves: List<TvDiscoverShelfV1>,
    allowed: (TvDiscoverScopeV1, Int) -> Boolean,
): List<HomeFeed> = scopes.flatMap { scope ->
    val format = TitleFormat.of(scope.mediaTypeId, scope.mediaSubtypeId)
    scope.feeds.filter { allowed(scope, it) }.distinct().sorted().mapNotNull { feed ->
        val kept = shelves.firstOrNull { it.scopeSlug == scope.slug && it.discoverFeedTypeId == feed }
        val prefix = "discover:${scope.slug}:$feed"
        val cards = if (scope.isCatalog) {
            kept?.catalogItems.orEmpty()
                .sortedByDescending { it.mediaStateTypeId == 3 }
                .distinctBy { it.namespace to it.externalId }
                .map { catalogCard("$prefix:${it.namespace}:${it.externalId}", it, format) }
        } else {
            kept?.items.orEmpty()
                .filter { it.mediaTypeId == scope.mediaTypeId }
                .distinctBy { it.workId }
                .map { discoverCard("$prefix:${it.mediaTypeId}:${it.workId}", it, format) }
        }
        if (cards.isEmpty()) null else HomeFeed("${scope.slug}:$feed", scope.slug, feed, format, cards)
    }
}
