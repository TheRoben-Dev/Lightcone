package dev.theroben.lightcone.tv

import android.app.PendingIntent
import android.content.Intent
import android.content.pm.PackageInstaller
import android.net.Uri
import android.os.Build
import android.provider.Settings
import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import java.net.HttpURLConnection
import java.net.URL
import java.security.MessageDigest

/**
 * Self-updates without the Play Store. Checks this repository's GitHub releases tagged androidtv-v*
 * (test builds are pre-releases, only on the Test channel; the desktop app's updater ignores these
 * tags), downloads lightcone-androidtv.apk, checks its SHA-256 and hands it to the system installer.
 * The first time, Android asks to allow installing apps from Lightcone; after that each update is one
 * confirmation.
 */
class Updater(private val a: MainActivity, private val emit: (String) -> Unit) {
    data class Release(val tag: String, val version: String, val test: Boolean, val apk: String, val sha: String?, val notes: String)

    @Volatile private var latest: Release? = null
    @Volatile private var checking = false
    @Volatile private var installing = false
    @Volatile private var error: String? = null
    @Volatile private var checked = false

    fun stateJson(): String {
        val l = latest
        return JSONObject()
            .put("current", BuildConfig.VERSION_NAME)
            .put("latest", l?.version ?: JSONObject.NULL)
            .put("available", l != null && newer(l.version, BuildConfig.VERSION_NAME))
            .put("notes", l?.notes ?: JSONObject.NULL)
            .put("test", Prefs.testChannel(a))
            .put("checking", checking)
            .put("installing", installing)
            .put("checked", checked)
            .put("error", error ?: JSONObject.NULL)
            .toString()
    }

    private fun publish() = emit(stateJson())

    fun check(quiet: Boolean) {
        if (checking) return
        checking = true
        if (!quiet) publish()
        Thread {
            try {
                latest = fetch()
                error = null
            } catch (e: Exception) {
                error = e.message ?: "no connection"
            } finally {
                checking = false
                checked = true
            }
            val available = latest?.let { newer(it.version, BuildConfig.VERSION_NAME) } == true
            if (!quiet || available) publish()
        }.start()
    }

    private fun fetch(): Release? {
        val api = "https://api.github.com/repos/${BuildConfig.UPDATE_REPO}/releases?per_page=40"
        val c = URL(api).openConnection() as HttpURLConnection
        c.setRequestProperty("Accept", "application/vnd.github+json")
        c.setRequestProperty("User-Agent", "LightconeTV")
        c.connectTimeout = 8000
        c.readTimeout = 12000
        val body = try {
            if (c.responseCode != 200) throw IllegalStateException("GitHub said ${c.responseCode}")
            c.inputStream.bufferedReader().readText()
        } finally {
            c.disconnect()
        }
        val test = Prefs.testChannel(a)
        val list = JSONArray(body)
        var best: Release? = null
        for (i in 0 until list.length()) {
            val r = list.getJSONObject(i)
            val tag = r.optString("tag_name")
            if (!tag.startsWith(BuildConfig.TAG_PREFIX) || r.optBoolean("draft")) continue
            val version = tag.removePrefix(BuildConfig.TAG_PREFIX)
            val isTest = version.contains("-test.")
            if (isTest && !test) continue
            if (isTest != r.optBoolean("prerelease")) continue
            var apk: String? = null
            var sha: String? = null
            val assets = r.optJSONArray("assets") ?: continue
            for (j in 0 until assets.length()) {
                val asset = assets.getJSONObject(j)
                when (asset.optString("name")) {
                    "lightcone-androidtv.apk" -> apk = asset.optString("browser_download_url")
                    "lightcone-androidtv.apk.sha256" -> sha = asset.optString("browser_download_url")
                }
            }
            if (apk == null || !official(apk)) continue
            if (best == null || newer(version, best.version)) best = Release(tag, version, isTest, apk, sha, r.optString("body"))
        }
        return best
    }

    private fun official(url: String) = url.startsWith("https://github.com/${BuildConfig.UPDATE_REPO}/releases/download/")

    fun install() {
        val r = latest ?: return check(quiet = false)
        if (installing) return
        // Android 8+: the user allows "install unknown apps" for Lightcone once.
        if (Build.VERSION.SDK_INT >= 26 && !a.packageManager.canRequestPackageInstalls()) {
            Prefs.setPendingApk(a, "ask")
            a.runOnUiThread {
                runCatching {
                    a.startActivity(Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES, Uri.parse("package:${a.packageName}")))
                }.onFailure {
                    error = "Allow Lightcone to install apps in Settings > Apps > Security & restrictions > Unknown sources."
                    publish()
                }
            }
            return
        }
        installing = true
        error = null
        publish()
        Thread {
            try {
                val file = download(r)
                commit(file)
            } catch (e: Exception) {
                error = e.message ?: "download failed"
            } finally {
                installing = false
                publish()
            }
        }.start()
    }

    /** Back from the "unknown apps" screen: carry on with the install if it was allowed. */
    fun resumePendingInstall() {
        if (Prefs.pendingApk(a) != "ask") return
        Prefs.setPendingApk(a, null)
        if (Build.VERSION.SDK_INT < 26 || a.packageManager.canRequestPackageInstalls()) install()
    }

    private fun download(r: Release): File {
        val dir = File(a.cacheDir, "updates").apply { mkdirs() }
        dir.listFiles()?.forEach { it.delete() }
        val file = File(dir, "lightcone-androidtv-${r.version}.apk")
        val digest = MessageDigest.getInstance("SHA-256")
        open(r.apk).use { input ->
            file.outputStream().use { out ->
                val buf = ByteArray(1 shl 16)
                while (true) {
                    val n = input.read(buf)
                    if (n < 0) break
                    digest.update(buf, 0, n)
                    out.write(buf, 0, n)
                }
            }
        }
        r.sha?.let { url ->
            val want = open(url).bufferedReader().readText().trim().split(Regex("\\s+")).first().lowercase()
            val got = digest.digest().joinToString("") { "%02x".format(it) }
            if (want != got) {
                file.delete()
                throw IllegalStateException("The download was damaged (checksum mismatch). Try again.")
            }
        }
        return file
    }

    private fun open(url: String): java.io.InputStream {
        var u = URL(url)
        repeat(5) {
            val c = u.openConnection() as HttpURLConnection
            c.instanceFollowRedirects = false
            c.setRequestProperty("User-Agent", "LightconeTV")
            c.connectTimeout = 10000
            c.readTimeout = 30000
            val code = c.responseCode
            if (code in 300..399) {
                u = URL(u, c.getHeaderField("Location"))
                c.disconnect()
                return@repeat
            }
            if (code != 200) throw IllegalStateException("Download failed (${code})")
            return c.inputStream
        }
        throw IllegalStateException("Too many redirects")
    }

    private fun commit(file: File) {
        val installer = a.packageManager.packageInstaller
        val params = PackageInstaller.SessionParams(PackageInstaller.SessionParams.MODE_FULL_INSTALL)
        params.setAppPackageName(a.packageName)
        if (Build.VERSION.SDK_INT >= 31) params.setRequireUserAction(PackageInstaller.SessionParams.USER_ACTION_NOT_REQUIRED)
        val id = installer.createSession(params)
        installer.openSession(id).use { session ->
            session.openWrite("lightcone.apk", 0, file.length()).use { out ->
                file.inputStream().use { it.copyTo(out) }
                session.fsync(out)
            }
            val intent = Intent(a, InstallReceiver::class.java)
            val flags = PendingIntent.FLAG_UPDATE_CURRENT or (if (Build.VERSION.SDK_INT >= 31) PendingIntent.FLAG_MUTABLE else 0)
            session.commit(PendingIntent.getBroadcast(a, id, intent, flags).intentSender)
        }
    }

    companion object {
        /** 0.1.0-test.3 < 0.1.0-test.4 < 0.1.0 < 0.1.1-test.1 */
        fun newer(a: String, than: String): Boolean = compare(a, than) > 0

        fun compare(a: String, b: String): Int {
            fun parse(v: String): List<Int> {
                val m = Regex("""^(\d+)\.(\d+)\.(\d+)(?:-test\.(\d+))?""").find(v.trim()) ?: return listOf(0, 0, 0, 0)
                val (x, y, z, t) = m.destructured
                return listOf(x.toInt(), y.toInt(), z.toInt(), t.toIntOrNull() ?: Int.MAX_VALUE)
            }
            val pa = parse(a)
            val pb = parse(b)
            for (i in 0..3) if (pa[i] != pb[i]) return pa[i].compareTo(pb[i])
            return 0
        }
    }
}
