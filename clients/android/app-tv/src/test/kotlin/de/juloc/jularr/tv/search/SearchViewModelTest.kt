package de.juloc.jularr.tv.search

import de.juloc.jularr.tv.TvContentFilter
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.delay
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withTimeout
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class SearchViewModelTest {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Default)

    @After fun tearDown() = scope.cancel()

    private class Call(val query: String, val filters: SearchFilters, val page: Int, val answer: CompletableDeferred<SearchPage> = CompletableDeferred())

    private class FakeSource : SearchSource {
        val calls = java.util.Collections.synchronizedList(mutableListOf<Call>())
        var auto: ((Call) -> SearchPage?)? = null
        override val canRemember = false
        override suspend fun options() = mapOf(
            SearchScope.MOVIES to SearchOptions(listOf(1, 2), listOf("US"), listOf(2, 3)),
            SearchScope.ANIME to SearchOptions(listOf(1), listOf("JP"), listOf(2, 3)),
        )
        override suspend fun page(query: String, filters: SearchFilters, page: Int, options: Map<SearchScope, SearchOptions>): SearchPage {
            val call = Call(query, filters, page)
            calls += call
            auto?.invoke(call)?.let { call.answer.complete(it) }
            return call.answer.await()
        }
        override suspend fun rememberedState(workId: Long): Boolean? = null
        override suspend fun setRemembered(workId: Long, remembered: Boolean): Boolean? = null
    }

    private fun page(vararg ids: Long, more: Boolean = false) = SearchPage(ids.map { searchCard(it) }, more)
    private fun viewModel(source: SearchSource) = SearchViewModel(source, scope, debounceMillis = 40, thisYear = 2026).also { it.onShown() }
    private fun <T> wait(block: suspend () -> T): T = runBlocking { withTimeout(5_000) { block() } }
    private suspend fun until(check: () -> Boolean) { while (!check()) delay(5) }
    private fun keys(vm: SearchViewModel) = vm.state.value.cards.map { it.key }

    @Test fun theFirstLoadStartsWithNoQueryAndNoFilters() = wait {
        val source = FakeSource().apply { auto = { page(1, 2) } }
        val vm = viewModel(source)
        until { vm.state.value.loaded }
        assertEquals(listOf("search:1", "search:2"), keys(vm))
        assertEquals("", source.calls.single().query)
        assertEquals(SearchFilters(), source.calls.single().filters)
        assertFalse(vm.state.value.loading)
    }

    @Test fun nothingIsAskedUntilSearchIsShown() = wait {
        val source = FakeSource().apply { auto = { page(1) } }
        val vm = SearchViewModel(source, scope, debounceMillis = 40, thisYear = 2026)
        delay(100)
        assertTrue(source.calls.isEmpty())
        vm.onShown()
        until { vm.state.value.loaded }
        vm.onShown()
        delay(50)
        assertEquals(1, source.calls.size)
    }

    @Test fun typingWaitsForAPauseAndAsksOnceWithTheFinalText() = wait {
        val source = FakeSource().apply { auto = { page(1) } }
        val vm = viewModel(source)
        until { vm.state.value.loaded }
        "abc".indices.forEach { vm.setQuery("abc".substring(0, it + 1)); delay(10) }
        until { source.calls.size >= 2 && !vm.state.value.loading }
        delay(100)
        assertEquals(listOf("", "abc"), source.calls.map { it.query })
    }

    @Test fun anOldAnswerNeverOverwritesANewerOne() = wait {
        val source = FakeSource()
        val vm = viewModel(source)
        until { source.calls.size == 1 }
        val first = source.calls[0]
        vm.setType(TvContentFilter.MOVIES)
        until { source.calls.size == 2 }
        source.calls[1].answer.complete(page(2))
        until { vm.state.value.loaded }
        first.answer.complete(page(1))
        delay(50)
        assertEquals(listOf("search:2"), keys(vm))
    }

    @Test fun theLastResultsStayWhileNewOnesLoad() = wait {
        val source = FakeSource().apply { auto = { if (it.filters.type == TvContentFilter.ALL) page(1, 2) else null } }
        val vm = viewModel(source)
        until { vm.state.value.loaded }
        vm.setType(TvContentFilter.SERIES)
        until { source.calls.size == 2 }
        assertTrue(vm.state.value.loading)
        assertEquals(listOf("search:1", "search:2"), keys(vm))
        source.calls[1].answer.complete(page(3))
        until { !vm.state.value.loading }
        assertEquals(listOf("search:3"), keys(vm))
    }

    @Test fun aFilterTheNewTypeDoesNotOfferIsClearedOnTheSwitch() = wait {
        val source = FakeSource().apply { auto = { page(1) } }
        val vm = viewModel(source)
        until { vm.state.value.options.genres.isNotEmpty() }
        vm.setGenre(2)
        until { source.calls.lastOrNull()?.filters?.genre == 2 }
        vm.setType(TvContentFilter.ANIME)
        until { source.calls.lastOrNull()?.filters?.type == TvContentFilter.ANIME }
        assertEquals(null, source.calls.last().filters.genre)
        assertEquals(listOf(1), vm.state.value.options.genres)
    }

    @Test fun popularityIsStoredAsNoSortAndAnotherSortIsKept() = wait {
        val source = FakeSource().apply { auto = { page(1) } }
        val vm = viewModel(source)
        until { vm.state.value.options.sorts.isNotEmpty() }
        vm.setSort(3)
        assertEquals(3, vm.state.value.filters.sort)
        vm.setSort(SortId.POPULARITY)
        assertEquals(null, vm.state.value.filters.sort)
    }

    @Test fun resetAsksAgainWithoutFiltersAndPagingAppendsWithoutDoubles() = wait {
        val source = FakeSource().apply { auto = { call -> if (call.page == 1) page(1, 2, more = true) else page(2, 3) } }
        val vm = viewModel(source)
        until { vm.state.value.loaded }
        vm.loadMore()
        until { keys(vm).size == 3 }
        assertEquals(listOf("search:1", "search:2", "search:3"), keys(vm))
        assertFalse(vm.state.value.canLoadMore)
        vm.setYear(2020)
        until { source.calls.lastOrNull()?.filters?.year == 2020 }
        vm.reset()
        until { source.calls.lastOrNull()?.filters?.year == null }
        assertFalse(vm.state.value.filters.narrowed)
    }

    @Test fun aFailureShowsTheErrorAndClearsStaleCards() = wait {
        val source = FakeSource().apply { auto = { page(1) } }
        val vm = viewModel(source)
        until { vm.state.value.loaded }
        source.auto = null
        vm.setQuery("x")
        until { source.calls.size == 2 }
        source.calls[1].answer.completeExceptionally(SearchException(SearchError.Unreachable))
        until { vm.state.value.error != null }
        assertEquals(SearchError.Unreachable, vm.state.value.error)
        assertTrue(vm.state.value.cards.isEmpty())
        source.auto = { page(5) }
        vm.retry()
        until { vm.state.value.error == null && vm.state.value.loaded && keys(vm).isNotEmpty() }
        assertEquals(listOf("search:5"), keys(vm))
    }
}
