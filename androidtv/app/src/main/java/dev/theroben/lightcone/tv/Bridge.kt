package dev.theroben.lightcone.tv

import android.webkit.JavascriptInterface
import org.json.JSONObject

/**
 * window.LightconeAndroid: what the web app (lib/tv/android.ts) and the connect page call. Runs on a
 * WebView binder thread; anything touching views hops to the main thread inside the callee.
 */
class Bridge(private val a: MainActivity) {
    @JavascriptInterface fun version(): String = BuildConfig.VERSION_NAME
    @JavascriptInterface fun exit() = a.exitApp()
    @JavascriptInterface fun caps(): String = Caps.json(a)
    @JavascriptInterface fun settings() = a.showConnect()

    // ---------------- player ----------------
    @JavascriptInterface fun playerOpen(url: String, start: Double, opts: String) =
        a.player.open(url, start, runCatching { JSONObject(opts) }.getOrDefault(JSONObject()))
    @JavascriptInterface fun playerPlay() = a.player.play()
    @JavascriptInterface fun playerPause() = a.player.pause()
    @JavascriptInterface fun playerSeek(seconds: Double) = a.player.seek(seconds)
    @JavascriptInterface fun playerStop() = a.player.stop()
    @JavascriptInterface fun playerAudio(order: Int) = a.player.selectAudio(order)
    @JavascriptInterface fun playerText(order: Int) = a.player.selectText(order)
    @JavascriptInterface fun playerFill(fill: Boolean) = a.player.setFill(fill)
    @JavascriptInterface fun playerState(): String = a.player.stateJson()

    // ---------------- updates ----------------
    @JavascriptInterface fun updateCheck() = a.updater.check(quiet = false)
    @JavascriptInterface fun updateState(): String = a.updater.stateJson()
    @JavascriptInterface fun updateInstall() = a.updater.install()
    /** "true" / "false" sets the test channel; "" just reads it. */
    @JavascriptInterface fun updateChannel(test: String): Boolean {
        if (test == "true" || test == "false") Prefs.setTestChannel(a, test == "true")
        return Prefs.testChannel(a)
    }

    // ---------------- connect page ----------------
    @JavascriptInterface fun server(): String = Prefs.server(a) ?: ""
    @JavascriptInterface fun lastError(): String = Prefs.lastError(a)?.also { Prefs.setLastError(a, null) } ?: ""

    @JavascriptInterface fun discover() = Discovery.scan(
        a,
        onFound = { f -> a.emit("lc:found", JSONObject().put("url", f.url).put("name", f.name).put("version", f.version).toString()) },
        onDone = { n -> a.emit("lc:scanned", JSONObject().put("count", n).toString()) },
    )

    /** Tries what was typed (or picked); on success saves it and opens the server. */
    @JavascriptInterface fun connect(input: String) {
        Thread {
            val found = Discovery.candidates(input).firstNotNullOfOrNull { Discovery.hello(it) }
            if (found == null) {
                a.emit("lc:connect", JSONObject().put("ok", false).put("error", "No Lightcone Server answered at $input.").toString())
            } else {
                Prefs.setServer(a, found.url)
                a.emit("lc:connect", JSONObject().put("ok", true).put("url", found.url).put("name", found.name).toString())
                a.openServer(found.url)
            }
        }.start()
    }
}
