package de.juloc.jularr.core.app.session

import de.juloc.jularr.core.app.server.ServerOrigin
import org.json.JSONArray
import org.json.JSONObject
import java.util.UUID

/** Where the slots are kept as one text. The Android store encrypts it. */
interface SecretText {
    fun read(): String?
    fun write(text: String)
}

/** The account slots per server, in one JSON text. */
class AccountSlots(private val secret: SecretText) : AccountPersistence {
    private fun read(): JSONObject = secret.read()?.let(::JSONObject) ?: JSONObject()

    private fun save(data: JSONObject) = secret.write(data.toString())

    private fun JSONObject.group(origin: String): JSONObject? = optJSONObject(ServerOrigin.normalize(origin))

    private fun JSONObject.slots(): List<JSONObject> =
        getJSONArray("slots").let { array -> List(array.length()) { array.getJSONObject(it) } }

    private fun newSlot(id: String) = JSONObject().put("id", id).put("label", "").put("token", "")

    @Synchronized
    override fun listAccounts(serverOrigin: String): List<SavedAccount> =
        read().group(serverOrigin)?.slots().orEmpty().map {
            SavedAccount(it.getString("id"), it.getString("label"), it.optString("token").isNotBlank())
        }

    @Synchronized
    override fun ensureAccount(serverOrigin: String): String {
        val origin = ServerOrigin.normalize(serverOrigin)
        val data = read()
        data.group(origin)?.let { group ->
            val id = group.getString("active")
            require(group.slots().any { it.getString("id") == id }) { "Active account not found." }
            return id
        }
        val id = UUID.randomUUID().toString()
        data.put(origin, JSONObject().put("active", id).put("slots", JSONArray().put(newSlot(id))))
        save(data)
        return id
    }

    @Synchronized
    override fun createAccount(serverOrigin: String): String {
        ensureAccount(serverOrigin)
        val data = read()
        val group = requireNotNull(data.group(serverOrigin))
        val id = UUID.randomUUID().toString()
        group.getJSONArray("slots").put(newSlot(id))
        group.put("active", id)
        save(data)
        return id
    }

    @Synchronized
    override fun activateAccount(serverOrigin: String, id: String) {
        val data = read()
        val group = requireNotNull(data.group(serverOrigin)) { "The server has no saved accounts." }
        require(group.slots().any { it.getString("id") == id }) { "Unknown account slot." }
        group.put("active", id)
        save(data)
    }

    @Synchronized
    override fun renameAccount(serverOrigin: String, id: String, label: String) {
        val data = read()
        val slot = data.group(serverOrigin)?.slots()?.firstOrNull { it.getString("id") == id } ?: return
        if (slot.getString("label") == label) return
        slot.put("label", label)
        save(data)
    }

    @Synchronized
    override fun removeAccount(serverOrigin: String, id: String) {
        val data = read()
        val group = data.group(serverOrigin) ?: return
        val all = group.slots()
        val next = nextActiveAccount(
            all.map { it.getString("id") to it.optString("token").isNotBlank() }, id, group.getString("active"),
        )
        if (next == null) {
            data.remove(ServerOrigin.normalize(serverOrigin))
        } else {
            val left = JSONArray()
            all.filter { it.getString("id") != id }.forEach { left.put(it) }
            group.put("slots", left).put("active", next)
        }
        save(data)
    }

    @Synchronized
    override fun loadToken(serverOrigin: String, id: String): String? {
        val slot = read().group(serverOrigin)?.slots()?.firstOrNull { it.getString("id") == id }
        return slot?.optString("token")?.takeIf(String::isNotBlank)
    }

    /** A late answer for a removed account finds no slot: its token stays forgotten. */
    @Synchronized
    override fun storeToken(serverOrigin: String, id: String, token: String?) {
        val data = read()
        val slot = data.group(serverOrigin)?.slots()?.firstOrNull { it.getString("id") == id } ?: return
        slot.put("token", token ?: "")
        save(data)
    }
}
