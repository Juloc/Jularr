package de.juloc.jularr.core.app.home

import de.juloc.jularr.core.app.media.Languages
import de.juloc.jularr.core.app.media.TitleFormat
import de.juloc.jularr.core.app.storage.JsonFiles
import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject

/**
 * The last Home that loaded well, as a small versioned JSON text, so the next start shows something at once.
 * It holds titles, posters and what a card opens, never a token. A text of another version or account is no snapshot.
 */
object HomeSnapshotCodec {
    const val VERSION = 1
    const val MAX_CARDS = 20

    fun encode(key: String, data: HomeData): String {
        val layout = checkNotNull(data.layout) { "A snapshot needs the layout." }
        return JSONObject()
            .put("version", VERSION)
            .put("key", key)
            .put("layout", JSONArray(layout.rows.map { row ->
                JSONObject().put("kind", row.kind).put("title", row.title ?: JSONObject.NULL)
                    .put("scope", row.scopeSlug ?: JSONObject.NULL).put("feed", row.feedTypeId ?: JSONObject.NULL)
            }))
            .put("library", cardsJson(capLibrary(data.library)))
            .put("continue", cardsJson(data.continueItems.take(MAX_CARDS)))
            .put("feeds", JSONArray(data.feeds.map { feed ->
                JSONObject().put("key", feed.key).put("scope", feed.scopeSlug).put("feed", feed.feedTypeId)
                    .put("format", feed.format.name).put("cards", cardsJson(feed.cards.take(MAX_CARDS)))
            }))
            .put("taste", JSONArray(data.taste.map { shelf ->
                JSONObject().put("scope", shelf.scopeSlug).put("cards", cardsJson(shelf.cards.take(MAX_CARDS)))
            }))
            .put("languages", data.languages?.let { JSONObject().put("audio", it.audio).put("subtitle", it.subtitle) } ?: JSONObject.NULL)
            .toString()
    }

    fun decode(key: String, text: String): HomeData? = try {
        val root = JSONObject(text)
        if (root.getInt("version") != VERSION || root.getString("key") != key) null
        else HomeData(
            layout = HomeLayout(root.getJSONArray("layout").objects().map { row ->
                HomeServerRow(row.getString("kind"), row.text("title"), row.text("scope"), row.number("feed"))
            }),
            library = cardsOf(root.getJSONArray("library")),
            continueItems = cardsOf(root.getJSONArray("continue")),
            feeds = root.getJSONArray("feeds").objects().map {
                HomeFeed(it.getString("key"), it.getString("scope"), it.getInt("feed"), formatOf(it.getString("format")), cardsOf(it.getJSONArray("cards")))
            },
            taste = root.getJSONArray("taste").objects().map { HomeTasteShelf(it.getString("scope"), cardsOf(it.getJSONArray("cards"))) },
            languages = root.optJSONObject("languages")?.let { Languages(it.getString("audio"), it.getString("subtitle")) },
        )
    } catch (_: JSONException) {
        null
    }

    private fun capLibrary(library: List<HomeCard>): List<HomeCard> {
        var series = 0
        var movies = 0
        return library.filter { if (it.format.isMovie) movies++ < MAX_CARDS else series++ < MAX_CARDS }
    }

    private fun cardsJson(cards: List<HomeCard>) = JSONArray(cards.map { card ->
        val target = card.target
        JSONObject()
            .put("key", card.key).put("title", card.title).put("image", card.imageUrl ?: JSONObject.NULL)
            .put("backdrop", card.backdropUrl ?: JSONObject.NULL).put("overview", card.overview ?: JSONObject.NULL)
            .put("year", card.year ?: JSONObject.NULL).put("rating", card.rating ?: JSONObject.NULL)
            .put("format", card.format.name).put("library", card.inLibrary)
            .put("progress", card.progress?.toDouble() ?: JSONObject.NULL)
            .put("resume", card.resume?.let {
                JSONObject().put("season", it.season ?: JSONObject.NULL).put("episode", it.episode ?: JSONObject.NULL)
                    .put("minutes", it.minutesLeft ?: JSONObject.NULL)
            } ?: JSONObject.NULL)
            .put("audio", JSONArray(card.audioLanguages)).put("subs", JSONArray(card.subtitleLanguages))
            .put("work", target.workId)
            .put("asset", (target as? HomeTarget.Resume)?.mediaAssetId ?: JSONObject.NULL)
    })

    private fun cardsOf(array: JSONArray): List<HomeCard> = array.objects().map { json ->
        val work = json.getLong("work")
        HomeCard(
            key = json.getString("key"),
            title = json.getString("title"),
            imageUrl = json.text("image"),
            backdropUrl = json.text("backdrop"),
            overview = json.text("overview"),
            year = json.number("year"),
            rating = if (json.isNull("rating")) null else json.getDouble("rating"),
            format = formatOf(json.getString("format")),
            inLibrary = json.getBoolean("library"),
            target = if (json.isNull("asset")) HomeTarget.Work(work) else HomeTarget.Resume(work, json.getLong("asset")),
            progress = if (json.isNull("progress")) null else json.getDouble("progress").toFloat(),
            resume = if (json.isNull("resume")) null else json.getJSONObject("resume").let {
                HomeResume(it.text("season"), it.text("episode"), if (it.isNull("minutes")) null else it.getLong("minutes"))
            },
            audioLanguages = json.getJSONArray("audio").strings(),
            subtitleLanguages = json.getJSONArray("subs").strings(),
        )
    }

    private fun formatOf(name: String): TitleFormat =
        TitleFormat.entries.firstOrNull { it.name == name } ?: throw JSONException("Unknown format.")

    private fun JSONArray.strings(): List<String> = List(length()) { getString(it) }

    private fun JSONArray.objects(): List<JSONObject> = List(length()) { getJSONObject(it) }

    private fun JSONObject.text(name: String): String? = if (isNull(name)) null else getString(name)

    private fun JSONObject.number(name: String): Int? = if (isNull(name)) null else getInt(name)
}

/** The snapshot files in the app's private cache folder, one per server and account. */
class HomeSnapshotStore(private val files: JsonFiles) {
    fun read(accountKey: String): HomeData? = files.read(fileOf(accountKey))?.let { HomeSnapshotCodec.decode(accountKey, it) }

    fun write(accountKey: String, data: HomeData) {
        if (data.layout != null) files.write(fileOf(accountKey), HomeSnapshotCodec.encode(accountKey, data))
    }

    fun delete(accountKey: String) = files.delete(fileOf(accountKey))

    private fun fileOf(accountKey: String) = "home-$accountKey.json"
}
