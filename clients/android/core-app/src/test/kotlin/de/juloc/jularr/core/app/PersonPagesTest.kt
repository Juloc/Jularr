package de.juloc.jularr.core.app

import de.juloc.jularr.core.api.catalog.TvPageV1
import de.juloc.jularr.core.api.catalog.TvPersonV1
import de.juloc.jularr.core.api.catalog.TvWorkCardV1
import de.juloc.jularr.core.app.media.Answer
import de.juloc.jularr.core.app.media.ask
import de.juloc.jularr.core.app.person.PersonData
import de.juloc.jularr.core.app.person.loadPerson
import kotlinx.coroutines.runBlocking
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class PersonPagesTest {
    private fun work(id: Long) = TvWorkCardV1(
        id, 1, null, "T$id", 2022, null, null, 1, true, 1, 0, 1, emptyList(), emptyList(), 1, 0,
    )

    /** Full pages up to [pages]; the one after that fails. */
    private class Server(private val pages: Int, private val make: (Long) -> TvWorkCardV1) : FakeCatalog() {
        override suspend fun person(personId: Long) = TvPersonV1(personId, "Name", null)

        override suspend fun personWorks(personId: Long, page: Int, pageSize: Int): TvPageV1<TvWorkCardV1> {
            check(page <= pages) { "No answer." }
            val first = (page - 1L) * pageSize
            return TvPageV1((1..pageSize).map { make(first + it) }, page, pageSize)
        }
    }

    @Test
    fun eachPageShowsAtOnceAndALaterFailureKeepsThem() = runBlocking {
        val parts = mutableListOf<PersonData>()
        val answer = ask { loadPerson(Server(2, ::work), 4, { null }) { parts += it } }
        assertTrue(answer is Answer.Failed)
        assertNull(parts.first().rows)
        assertEquals(listOf(100, 200), parts.drop(1).map { it.rows!!.more.size })
    }
}
