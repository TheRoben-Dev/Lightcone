package dev.theroben.lightcone.tv

import android.content.Context
import android.net.ConnectivityManager
import org.json.JSONObject
import java.net.HttpURLConnection
import java.net.Inet4Address
import java.net.InetSocketAddress
import java.net.Socket
import java.net.URL
import java.util.concurrent.Executors
import java.util.concurrent.TimeUnit

/**
 * Finds Lightcone Server on the home network: tries port 8650 on every address of the TV's own /24
 * (a few seconds with 48 parallel probes) and keeps the ones whose /api/hello answers like Lightcone.
 */
object Discovery {
    const val PORT = 8650

    data class Found(val url: String, val name: String, val version: String)

    fun scan(context: Context, onFound: (Found) -> Unit, onDone: (Int) -> Unit) {
        Thread {
            val prefix = ownPrefix(context)
            var count = 0
            if (prefix != null) {
                val pool = Executors.newFixedThreadPool(48)
                for (i in 1..254) {
                    val host = "$prefix.$i"
                    pool.execute {
                        if (open(host)) hello("http://$host:$PORT")?.let {
                            synchronized(this) { count++ }
                            onFound(it)
                        }
                    }
                }
                pool.shutdown()
                pool.awaitTermination(20, TimeUnit.SECONDS)
            }
            onDone(count)
        }.start()
    }

    private fun ownPrefix(context: Context): String? {
        val cm = context.getSystemService(Context.CONNECTIVITY_SERVICE) as ConnectivityManager
        val props = cm.getLinkProperties(cm.activeNetwork) ?: return null
        val v4 = props.linkAddresses.map { it.address }.firstOrNull { it is Inet4Address && !it.isLoopbackAddress } ?: return null
        return v4.hostAddress?.substringBeforeLast('.')
    }

    private fun open(host: String): Boolean = try {
        Socket().use { it.connect(InetSocketAddress(host, PORT), 350); true }
    } catch (_: Exception) {
        false
    }

    /** Asks a server address for /api/hello; null when it isn't Lightcone Server. */
    fun hello(base: String): Found? = try {
        val c = URL(base.trimEnd('/') + "/api/hello").openConnection() as HttpURLConnection
        c.connectTimeout = 2500
        c.readTimeout = 4000
        c.setRequestProperty("Accept", "application/json")
        try {
            if (c.responseCode != 200) null else {
                val j = JSONObject(c.inputStream.bufferedReader().readText())
                if (!j.has("version") || !j.has("setup")) null
                else Found(base.trimEnd('/'), j.optString("name", "Lightcone Server"), j.optString("version"))
            }
        } finally {
            c.disconnect()
        }
    } catch (_: Exception) {
        null
    }

    /** "192.168.0.10", "lumen:8650", "https://lumen.tail1234.ts.net" -> candidate base URLs to try in order. */
    fun candidates(input: String): List<String> {
        val t = input.trim().trimEnd('/')
        if (t.isEmpty()) return emptyList()
        if (t.startsWith("http://") || t.startsWith("https://")) return listOf(t)
        val hasPort = Regex(""":\d+$""").containsMatchIn(t)
        return if (hasPort) listOf("http://$t", "https://$t")
        else listOf("http://$t:$PORT", "https://$t", "http://$t")
    }
}
