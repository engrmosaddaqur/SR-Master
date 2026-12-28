package com.mosaddaq.srmaster.util

import org.json.JSONObject
import java.net.HttpURLConnection
import java.net.URL

data class UpdateResult(
    val ok: Boolean,
    val updateAvailable: Boolean,
    val currentVersion: String,
    val latestVersion: String,
    val releaseUrl: String,
    val message: String
)

/**
 * Lightweight GitHub Releases update checker using standard HttpURLConnection.
 */
object UpdateChecker {
    const val CURRENT_VERSION = "1.0.0"

    fun checkLatest(repoRaw: String): UpdateResult {
        val repo = repoRaw.trim().trim('/')
        if (repo.isEmpty() || !repo.contains('/')) {
            return UpdateResult(
                ok = false,
                updateAvailable = false,
                currentVersion = CURRENT_VERSION,
                latestVersion = CURRENT_VERSION,
                releaseUrl = "",
                message = "Set your GitHub repository (owner/repo) in Settings first."
            )
        }

        var conn: HttpURLConnection? = null
        return try {
            conn = (URL("https://api.github.com/repos/$repo/releases/latest").openConnection() as HttpURLConnection).apply {
                requestMethod = "GET"
                connectTimeout = 6000
                readTimeout = 6000
                setRequestProperty("Accept", "application/vnd.github+json")
                setRequestProperty("User-Agent", "SRMaster-Android/$CURRENT_VERSION")
            }
            val code = conn.responseCode
            if (code !in 200..299) {
                return UpdateResult(
                    ok = false,
                    updateAvailable = false,
                    currentVersion = CURRENT_VERSION,
                    latestVersion = CURRENT_VERSION,
                    releaseUrl = "https://github.com/$repo/releases",
                    message = "Unable to check updates (HTTP $code)."
                )
            }
            val body = conn.inputStream.bufferedReader().use { it.readText() }
            val json = JSONObject(body)
            val tag = json.optString("tag_name", "").trimStart('v', 'V')
            val url = json.optString("html_url", "https://github.com/$repo/releases")
            val newer = isNewer(tag, CURRENT_VERSION)
            UpdateResult(
                ok = true,
                updateAvailable = newer,
                currentVersion = CURRENT_VERSION,
                latestVersion = tag.ifEmpty { CURRENT_VERSION },
                releaseUrl = url,
                message = if (newer) "New version v$tag is available! (Current: v$CURRENT_VERSION)"
                else "You are up to date (v$CURRENT_VERSION)."
            )
        } catch (ex: Exception) {
            UpdateResult(
                ok = false,
                updateAvailable = false,
                currentVersion = CURRENT_VERSION,
                latestVersion = CURRENT_VERSION,
                releaseUrl = "",
                message = "Update check failed: ${ex.message ?: "network error"}"
            )
        } finally {
            conn?.disconnect()
        }
    }

    private fun isNewer(latest: String, current: String): Boolean {
        val lp = latest.substringBefore('-').split('.').map { it.toIntOrNull() ?: 0 }
        val cp = current.substringBefore('-').split('.').map { it.toIntOrNull() ?: 0 }
        val len = maxOf(lp.size, cp.size)
        for (i in 0 until len) {
            val a = lp.getOrElse(i) { 0 }
            val b = cp.getOrElse(i) { 0 }
            if (a != b) return a > b
        }
        return false
    }
}
