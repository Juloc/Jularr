package de.juloc.jularr.core.app.search

import de.juloc.jularr.core.app.storage.JsonFiles
import org.json.JSONArray
import org.json.JSONException

const val RECENT_SEARCHES_LIMIT = 8

/** The last searches of each account, newest first. [key] is the account's file key. */
class RecentSearches(private val files: JsonFiles) {
    fun read(key: String): List<String> {
        val stored = files.read(key) ?: return emptyList()
        return try {
            val array = JSONArray(stored)
            (0 until array.length()).map { array.getString(it) }
        } catch (_: JSONException) {
            emptyList()
        }
    }

    fun add(key: String, query: String): List<String> {
        val text = query.trim()
        if (text.isEmpty()) return read(key)
        val next = (listOf(text) + read(key).filterNot { it.equals(text, ignoreCase = true) }).take(RECENT_SEARCHES_LIMIT)
        files.write(key, JSONArray(next).toString())
        return next
    }

    fun forget(key: String) = files.delete(key)
}
