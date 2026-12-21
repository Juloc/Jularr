package de.juloc.jularr.tv.home

import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject
import java.io.File
import java.io.IOException
import java.nio.file.Files
import java.nio.file.StandardCopyOption
import java.security.MessageDigest

/**
 * The last Home that loaded well, as a small versioned JSON text, so the next start shows something at once.
 * It holds titles, posters and what a card opens, never a token. A text of another version or another account is no snapshot.
 */
internal object HomeSnapshotCodec {
    const val VERSION = 1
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

    private fun cardsJson(cards: List<HomeCard>) = JSONArray(cards.map { card ->
        JSONObject()
            .put("key", card.key).put("title", card.title).put("image", card.imageUrl ?: JSONObject.NULL)
            .put("format", card.format.name).put("progress", card.progress?.toDouble() ?: JSONObject.NULL)
            .put("spotlight", spotlightJson(card.spotlight)).put("target", targetJson(card.target))
    })

    private fun cardsOf(array: JSONArray): List<HomeCard> = array.objects().map { json ->
        HomeCard(
            key = json.getString("key"),
            title = json.getString("title"),
            imageUrl = json.stringOrNull("image"),
            format = formatOf(json.getString("format")),
            spotlight = spotlightOf(json.getJSONObject("spotlight")),
            target = targetOf(json.getJSONObject("target")),
            progress = if (json.isNull("progress")) null else json.getDouble("progress").toFloat(),
        )
    }

    private fun spotlightJson(spotlight: HomeSpotlight) = JSONObject()
        .put("title", spotlight.title).put("image", spotlight.imageUrl ?: JSONObject.NULL)
        .put("overview", spotlight.overview ?: JSONObject.NULL).put("facts", JSONArray(spotlight.facts.map(::factJson)))

    private fun spotlightOf(json: JSONObject) = HomeSpotlight(
        title = json.getString("title"),
        imageUrl = json.stringOrNull("image"),
        facts = json.getJSONArray("facts").objects().map(::factOf),
        overview = json.stringOrNull("overview"),
    )

    private fun factJson(fact: HomeFact): JSONObject = when (fact) {
        is HomeFact.Text -> JSONObject().put("type", "text").put("value", fact.value)
        is HomeFact.Season -> JSONObject().put("type", "season").put("value", fact.number)
        is HomeFact.Episode -> JSONObject().put("type", "episode").put("value", fact.number)
        is HomeFact.MinutesLeft -> JSONObject().put("type", "minutes").put("value", fact.minutes)
        HomeFact.InLibrary -> JSONObject().put("type", "library")
    }

    private fun factOf(json: JSONObject): HomeFact = when (json.getString("type")) {
        "text" -> HomeFact.Text(json.getString("value"))
        "season" -> HomeFact.Season(json.getString("value"))
        "episode" -> HomeFact.Episode(json.getString("value"))
        "minutes" -> HomeFact.MinutesLeft(json.getLong("value"))
        "library" -> HomeFact.InLibrary
        else -> throw JSONException("Unknown fact.")
    }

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

    private fun JSONArray.objects(): List<JSONObject> = List(length()) { getJSONObject(it) }

    private fun JSONObject.stringOrNull(name: String): String? = if (isNull(name)) null else getString(name)

    private fun JSONObject.intOrNull(name: String): Int? = if (isNull(name)) null else getInt(name)
}

/** The snapshot files in the app's private cache folder, one per server and account. */
internal class HomeSnapshotStore(private val directory: File) {
    fun read(accountKey: String): HomeData? {
        val file = fileOf(accountKey)
        if (!file.isFile) return null
        val text = try {
            file.readText()
        } catch (_: IOException) {
            return null
        }
        return HomeSnapshotCodec.decode(accountKey, text)
    }

    fun write(accountKey: String, data: HomeData) {
        if (data.layout == null) return
        val target = fileOf(accountKey)
        val temporary = File(directory, "${target.name}.tmp")
        try {
            directory.mkdirs()
            temporary.writeText(HomeSnapshotCodec.encode(accountKey, data))
            Files.move(temporary.toPath(), target.toPath(), StandardCopyOption.REPLACE_EXISTING)
        } catch (_: IOException) {
            temporary.delete()
        }
    }

    fun deleteAll() {
        directory.listFiles()?.forEach { it.delete() }
    }

    private fun fileOf(accountKey: String) = File(directory, "home-$accountKey.json")

    companion object {
        /** A name for one server and account that says nothing about either. */
        fun keyOf(serverOrigin: String, account: String?): String =
            MessageDigest.getInstance("SHA-256").digest("$serverOrigin\n${account.orEmpty()}".toByteArray())
                .joinToString("") { "%02x".format(it) }
    }
}
