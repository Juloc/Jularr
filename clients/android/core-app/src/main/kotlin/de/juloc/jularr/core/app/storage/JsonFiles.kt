package de.juloc.jularr.core.app.storage

import java.io.File
import java.io.IOException
import java.nio.file.Files
import java.nio.file.StandardCopyOption
import java.security.MessageDigest

/** Small text files in one private folder, written whole or not at all. */
class JsonFiles(private val directory: File) {
    fun read(name: String): String? {
        val file = File(directory, name)
        if (!file.isFile) return null
        return try {
            file.readText()
        } catch (_: IOException) {
            null
        }
    }

    fun write(name: String, text: String) {
        val target = File(directory, name)
        val temporary = File(directory, "$name.tmp")
        try {
            directory.mkdirs()
            temporary.writeText(text)
            Files.move(temporary.toPath(), target.toPath(), StandardCopyOption.REPLACE_EXISTING)
        } catch (_: IOException) {
            temporary.delete()
        }
    }

    fun delete(name: String) {
        File(directory, name).delete()
    }

    fun deleteAll() {
        directory.listFiles()?.forEach { it.delete() }
    }
}

/** A name for one server and account that says nothing about either. */
fun accountFileKey(serverOrigin: String, account: String?): String =
    MessageDigest.getInstance("SHA-256").digest("$serverOrigin\n${account.orEmpty()}".toByteArray())
        .joinToString("") { "%02x".format(it) }
