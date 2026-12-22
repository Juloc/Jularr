package de.juloc.jularr.tv.home

import de.juloc.jularr.tv.TvJsonFiles
import de.juloc.jularr.tv.TvLanguages
import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject

/**
 * The last Home that loaded well, as a small versioned JSON text, so the next start shows something at once.
 * It holds titles, posters and what a card opens, never a token. A text of another version or another account is no snapshot.
 */
internal object HomeSnapshotCodec {
    const val VERSION = 3
    const val MAX_CARDS = 20

    fun encode(key: String, data: HomeData): String {
        val layout = checkNotNull(data.layout) { "A snapshot needs the layout." }
        return JSONObject()
            .put("version", VERSION)
            .put("key", key)
            .put("layout", layoutJson(layout))
            .put("library", cardsJson(capLibrary(data.library)))
            .put("continue", cardsJson(data.continueItems.take(MAX_CARDS)))
            .put("feeds", JSONArray(data.feeds.map { feedJson(it) }))
            .put("taste", JSONArray(data.taste.map { tasteJson(it) }))
            .put("languages", data.languages?.let { JSONObject().put("audio", it.audio).put("subtitle", it.subtitle) } ?: JSONObject.NULL)
            .toString()
    }

    fun decode(key: String, text: String): HomeData? = try {
        val root = JSONObject(text)
        if (root.getInt("version") != VERSION || root.getString("key") != key) null
        else HomeData(
            layout = layoutOf(root.getJSONObject("layout")),
            library = cardsOf(root.getJSONArray("library")),
            continueItems = cardsOf(root.getJSONArray("continue")),
            feeds = root.getJSONArray("feeds").objects().map(::feedOf),
            taste = root.getJSONArray("taste").objects().map(::tasteOf),
            languages = root.optJSONObject("languages")?.let { TvLanguages(it.getString("audio"), it.getString("subtitle")) },
        )
    } catch (_: JSONException) {
        null
    }

    private fun capLibrary(library: List<HomeCard>): List<HomeCard> {
        var series = 0
        var movies = 0
        return library.filter { if (it.format.isMovie) movies++ < MAX_CARDS else series++ < MAX_CARDS }
    }

    private fun layoutJson(layout: HomeLayout): JSONObject = when (layout) {
        is HomeLayout.Server -> JSONObject().put("type", "server").put("rows", JSONArray(layout.rows.map { row ->
            JSONObject().put("kind", row.kind).put("title", row.title)
                .put("scope", row.scopeSlug ?: JSONObject.NULL).put("feed", row.feedTypeId ?: JSONObject.NULL)
        }))
        is HomeLayout.Shelves -> JSONObject().put("type", "shelves").put("order", JSONArray(layout.order))
    }

    private fun layoutOf(json: JSONObject): HomeLayout = when (json.getString("type")) {
        "server" -> HomeLayout.Server(json.getJSONArray("rows").objects().map { row ->
            HomeServerRow(row.getString("kind"), row.getString("title"), row.stringOrNull("scope"), row.intOrNull("feed"))
        })
        "shelves" -> HomeLayout.Shelves(json.getJSONArray("order").let { order -> List(order.length()) { order.getInt(it) } })
        else -> throw JSONException("Unknown layout.")
    }

    private fun feedJson(feed: HomeFeed) = JSONObject()
        .put("key", feed.key).put("scope", feed.scopeSlug).put("feed", feed.feedTypeId)
        .put("format", feed.format.name).put("cards", cardsJson(feed.cards.take(MAX_CARDS)))

    private fun feedOf(json: JSONObject) = HomeFeed(
        key = json.getString("key"),
        scopeSlug = json.getString("scope"),
        feedTypeId = json.getInt("feed"),
        format = formatOf(json.getString("format")),
        cards = cardsOf(json.getJSONArray("cards")),
    )

    private fun tasteJson(shelf: HomeTasteShelf) = JSONObject()
        .put("scope", shelf.scopeSlug).put("cards", cardsJson(shelf.cards.take(MAX_CARDS)))

    private fun tasteOf(json: JSONObject) = HomeTasteShelf(json.getString("scope"), cardsOf(json.getJSONArray("cards")))

    private fun cardsJson(cards: List<HomeCard>) = JSONArray(cards.map { card ->
        JSONObject()
            .put("key", card.key).put("title", card.title).put("image", card.imageUrl ?: JSONObject.NULL)
            .put("backdrop", card.backdropUrl ?: JSONObject.NULL).put("overview", card.overview ?: JSONObject.NULL)
            .put("year", card.year ?: JSONObject.NULL).put("rating", card.rating ?: JSONObject.NULL)
            .put("format", card.format.name).put("library", card.inLibrary)
            .put("progress", card.progress?.toDouble() ?: JSONObject.NULL)
            .put("resume", card.resume?.let(::resumeJson) ?: JSONObject.NULL)
            .put("audio", JSONArray(card.audioLanguages)).put("subs", JSONArray(card.subtitleLanguages))
            .put("target", targetJson(card.target))
    })

    private fun cardsOf(array: JSONArray): List<HomeCard> = array.objects().map { json ->
        HomeCard(
            key = json.getString("key"),
            title = json.getString("title"),
            imageUrl = json.stringOrNull("image"),
            backdropUrl = json.stringOrNull("backdrop"),
            overview = json.stringOrNull("overview"),
            year = json.intOrNull("year"),
            rating = if (json.isNull("rating")) null else json.getDouble("rating"),
            format = formatOf(json.getString("format")),
            inLibrary = json.getBoolean("library"),
            target = targetOf(json.getJSONObject("target")),
            progress = if (json.isNull("progress")) null else json.getDouble("progress").toFloat(),
            resume = if (json.isNull("resume")) null else resumeOf(json.getJSONObject("resume")),
            audioLanguages = json.getJSONArray("audio").strings(),
            subtitleLanguages = json.getJSONArray("subs").strings(),
        )
    }

    private fun resumeJson(resume: HomeResume) = JSONObject()
        .put("season", resume.season ?: JSONObject.NULL).put("episode", resume.episode ?: JSONObject.NULL)
        .put("minutes", resume.minutesLeft ?: JSONObject.NULL)

    private fun resumeOf(json: JSONObject) = HomeResume(
        season = json.stringOrNull("season"),
        episode = json.stringOrNull("episode"),
        minutesLeft = if (json.isNull("minutes")) null else json.getLong("minutes"),
    )

    private fun targetJson(target: HomeTarget): JSONObject = when (target) {
        is HomeTarget.Work -> JSONObject().put("type", "work").put("work", target.workId)
            .put("season", target.seasonNumber ?: JSONObject.NULL)
        is HomeTarget.Resume -> JSONObject().put("type", "resume").put("work", target.workId)
            .put("asset", target.mediaAssetId).put("title", target.title)
    }

    private fun targetOf(json: JSONObject): HomeTarget = when (json.getString("type")) {
        "work" -> HomeTarget.Work(json.getLong("work"), json.intOrNull("season"))
        "resume" -> HomeTarget.Resume(json.getLong("work"), json.getLong("asset"), json.getString("title"))
        else -> throw JSONException("Unknown target.")
    }

    private fun formatOf(name: String): HomeFormat =
        HomeFormat.entries.firstOrNull { it.name == name } ?: throw JSONException("Unknown format.")

    private fun JSONArray.strings(): List<String> = List(length()) { getString(it) }

    private fun JSONArray.objects(): List<JSONObject> = List(length()) { getJSONObject(it) }

    private fun JSONObject.stringOrNull(name: String): String? = if (isNull(name)) null else getString(name)

    private fun JSONObject.intOrNull(name: String): Int? = if (isNull(name)) null else getInt(name)
}

/** What the start already read from the snapshot file of [accountKey]; [data] is null when there is none. */
internal class HomeSnapshotPreload(val accountKey: String, val data: HomeData?)

/** The snapshot files in the app's private cache folder, one per server and account. */
internal class HomeSnapshotStore(private val files: TvJsonFiles) {
    fun read(accountKey: String): HomeData? =
        files.read(fileOf(accountKey))?.let { HomeSnapshotCodec.decode(accountKey, it) }

    fun write(accountKey: String, data: HomeData) {
        if (data.layout == null) return
        files.write(fileOf(accountKey), HomeSnapshotCodec.encode(accountKey, data))
    }

    fun deleteAll() = files.deleteAll()

    private fun fileOf(accountKey: String) = "home-$accountKey.json"
}
