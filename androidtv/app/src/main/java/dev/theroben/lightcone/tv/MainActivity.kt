package dev.theroben.lightcone.tv

import android.annotation.SuppressLint
import android.graphics.Color
import android.net.Uri
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.view.KeyEvent
import android.view.View
import android.view.ViewGroup
import android.webkit.CookieManager
import android.webkit.WebResourceError
import android.webkit.WebResourceRequest
import android.webkit.WebResourceResponse
import android.webkit.WebView
import android.widget.FrameLayout
import androidx.appcompat.app.AppCompatActivity
import androidx.core.view.WindowCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.WindowInsetsControllerCompat
import androidx.media3.ui.PlayerView
import androidx.webkit.WebViewAssetLoader
import androidx.webkit.WebViewClientCompat
import org.json.JSONObject

/**
 * The whole app is one screen: Lightcone Server's own web app in a WebView (TV mode), over a native
 * Media3 player that only shows while something plays. The first launch (or "Change server") shows the
 * bundled connect page instead, which finds the server on the network.
 */
class MainActivity : AppCompatActivity() {
    lateinit var web: WebView
        private set
    lateinit var playerView: PlayerView
        private set
    lateinit var player: NativePlayer
        private set
    lateinit var updater: Updater
        private set
    private lateinit var bridge: Bridge
    private val main = Handler(Looper.getMainLooper())
    private var lastUpdateCheck = 0L

    private val assets by lazy {
        WebViewAssetLoader.Builder()
            .addPathHandler("/assets/", WebViewAssetLoader.AssetsPathHandler(this))
            .build()
    }

    @SuppressLint("SetJavaScriptEnabled")
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        WindowCompat.setDecorFitsSystemWindows(window, false)
        WindowInsetsControllerCompat(window, window.decorView).apply {
            hide(WindowInsetsCompat.Type.systemBars())
            systemBarsBehavior = WindowInsetsControllerCompat.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE
        }

        val root = FrameLayout(this).apply { setBackgroundColor(Color.parseColor("#070608")) }
        playerView = PlayerView(this).apply {
            useController = false
            setShutterBackgroundColor(Color.BLACK)
            setKeepContentOnPlayerReset(false)
            visibility = View.GONE
            isFocusable = false
        }
        web = WebView(this).apply {
            setBackgroundColor(Color.TRANSPARENT)
            isFocusable = true
            isFocusableInTouchMode = true
            settings.javaScriptEnabled = true
            settings.domStorageEnabled = true
            settings.mediaPlaybackRequiresUserGesture = false
            settings.loadWithOverviewMode = true
            settings.useWideViewPort = true
            settings.userAgentString = settings.userAgentString + " LightconeTV/" + BuildConfig.VERSION_NAME
        }
        CookieManager.getInstance().setAcceptCookie(true)
        CookieManager.getInstance().setAcceptThirdPartyCookies(web, true)
        root.addView(playerView, ViewGroup.LayoutParams(-1, -1))
        root.addView(web, ViewGroup.LayoutParams(-1, -1))
        setContentView(root)

        player = NativePlayer(this, playerView) { json -> emit("lc:native", json) }
        updater = Updater(this) { json -> emit("lc:update", json) }
        bridge = Bridge(this)
        web.addJavascriptInterface(bridge, "LightconeAndroid")
        web.webViewClient = Client()
        web.webChromeClient = Dialogs(this)

        val server = Prefs.server(this)
        if (server == null || intent?.getBooleanExtra("connect", false) == true) showConnect() else openServer(server)
    }

    override fun onResume() {
        super.onResume()
        updater.resumePendingInstall()
        // Check for a new version of this app at launch, then at most every 6 hours.
        val now = System.currentTimeMillis()
        if (now - lastUpdateCheck > 6 * 3600_000L) {
            lastUpdateCheck = now
            main.postDelayed({ updater.check(quiet = true) }, 8000)
        }
        web.onResume()
    }

    override fun onPause() {
        web.onPause()
        player.pauseForBackground()
        CookieManager.getInstance().flush()
        super.onPause()
    }

    override fun onDestroy() {
        player.release()
        web.destroy()
        super.onDestroy()
    }

    // ---------------- navigation ----------------

    fun showConnect() {
        main.post {
            player.stop()
            web.loadUrl("https://appassets.androidplatform.net/assets/connect/index.html")
        }
    }

    fun openServer(url: String) {
        main.post { web.loadUrl(url.trimEnd('/') + "/") }
    }

    private fun onConnectPage() = web.url?.startsWith("https://appassets.androidplatform.net/") == true

    fun exitApp() = main.post { finish() }

    /** Sends a window CustomEvent to the page; detail is JSON text. */
    fun emit(event: String, json: String) {
        main.post {
            web.evaluateJavascript(
                "window.dispatchEvent(new CustomEvent(${JSONObject.quote(event)},{detail:$json}))",
                null,
            )
        }
    }

    private fun jsKey(key: String, repeat: Boolean = false) {
        web.evaluateJavascript(
            "(function(){var t=document.activeElement||document.body;t.dispatchEvent(new KeyboardEvent('keydown',{key:${JSONObject.quote(key)},repeat:$repeat,bubbles:true,cancelable:true}));})()",
            null,
        )
    }

    private fun jsKeyUp(key: String) {
        web.evaluateJavascript(
            "(function(){var t=document.activeElement||document.body;t.dispatchEvent(new KeyboardEvent('keyup',{key:${JSONObject.quote(key)},bubbles:true,cancelable:true}));})()",
            null,
        )
    }

    /** Back: the page decides (sheet, page, sidebar, leave). A page without TV mode falls back to history, then exit. */
    private fun back() {
        web.evaluateJavascript(
            "(function(){if(!window.LightconeShell&&!window.lcConnect)return 'no';window.dispatchEvent(new CustomEvent('lc:back'));return 'ok';})()",
        ) { r ->
            if (r?.contains("ok") != true) {
                if (web.canGoBack()) web.goBack() else finish()
            }
        }
    }

    // ---------------- remote and controller keys ----------------

    override fun dispatchKeyEvent(event: KeyEvent): Boolean {
        val code = event.keyCode
        val down = event.action == KeyEvent.ACTION_DOWN
        val up = event.action == KeyEvent.ACTION_UP
        val repeat = event.repeatCount > 0
        // Keys the page gets as standard key values (media keys never reach a WebView reliably).
        val named = when (code) {
            KeyEvent.KEYCODE_MEDIA_PLAY_PAUSE, KeyEvent.KEYCODE_HEADSETHOOK -> "MediaPlayPause"
            KeyEvent.KEYCODE_MEDIA_PLAY -> "MediaPlay"
            KeyEvent.KEYCODE_MEDIA_PAUSE -> "MediaPause"
            KeyEvent.KEYCODE_MEDIA_STOP -> "MediaStop"
            KeyEvent.KEYCODE_MEDIA_FAST_FORWARD -> "MediaFastForward"
            KeyEvent.KEYCODE_MEDIA_REWIND -> "MediaRewind"
            KeyEvent.KEYCODE_MEDIA_NEXT -> "MediaTrackNext"
            KeyEvent.KEYCODE_MEDIA_PREVIOUS -> "MediaTrackPrevious"
            KeyEvent.KEYCODE_CHANNEL_UP, KeyEvent.KEYCODE_BUTTON_L1 -> "ChannelUp"
            KeyEvent.KEYCODE_CHANNEL_DOWN, KeyEvent.KEYCODE_BUTTON_R1 -> "ChannelDown"
            KeyEvent.KEYCODE_MENU, KeyEvent.KEYCODE_INFO, KeyEvent.KEYCODE_BUTTON_SELECT -> "ContextMenu"
            KeyEvent.KEYCODE_PROG_RED -> "ColorF0Red"
            KeyEvent.KEYCODE_PROG_GREEN -> "ColorF1Green"
            KeyEvent.KEYCODE_PROG_YELLOW -> "ColorF2Yellow"
            KeyEvent.KEYCODE_PROG_BLUE -> "ColorF3Blue"
            KeyEvent.KEYCODE_BUTTON_X -> "Backspace"   // Lightcone keyboard: X deletes
            KeyEvent.KEYCODE_BUTTON_Y -> " "           // and Y adds a space
            KeyEvent.KEYCODE_BUTTON_START -> "MediaPlayPause"
            else -> null
        }
        if (named != null) {
            if (down) jsKey(named, repeat)
            return true
        }
        when (code) {
            KeyEvent.KEYCODE_BACK, KeyEvent.KEYCODE_BUTTON_B, KeyEvent.KEYCODE_ESCAPE -> {
                if (up && !event.isCanceled) back()
                return true
            }
            // OK / A as Enter, with repeats kept so holding OK opens a tile's menu.
            KeyEvent.KEYCODE_DPAD_CENTER, KeyEvent.KEYCODE_BUTTON_A, KeyEvent.KEYCODE_NUMPAD_ENTER -> {
                if (down) jsKey("Enter", repeat) else if (up) jsKeyUp("Enter")
                return true
            }
        }
        return super.dispatchKeyEvent(event)
    }

    // ---------------- web client ----------------

    private inner class Client : WebViewClientCompat() {
        override fun shouldInterceptRequest(view: WebView, request: WebResourceRequest): WebResourceResponse? =
            assets.shouldInterceptRequest(request.url)

        override fun shouldOverrideUrlLoading(view: WebView, request: WebResourceRequest): Boolean {
            // Links off the server (docs, Tailscale) aren't browsable on a TV: stay put.
            val target = request.url
            val server = Prefs.server(this@MainActivity)?.let(Uri::parse)
            val local = target.host == "appassets.androidplatform.net" || (server != null && target.host == server.host && target.port == server.port)
            return !local
        }

        override fun onReceivedError(view: WebView, request: WebResourceRequest, error: androidx.webkit.WebResourceErrorCompat) {
            if (request.isForMainFrame && !onConnectPage()) {
                // The server didn't answer: back to the connect page, which says so and retries.
                Prefs.setLastError(this@MainActivity, "Couldn't reach ${Prefs.server(this@MainActivity) ?: "the server"}.")
                showConnect()
            }
        }
    }

    @Suppress("unused")
    private fun describe(e: WebResourceError) = e.description
}
