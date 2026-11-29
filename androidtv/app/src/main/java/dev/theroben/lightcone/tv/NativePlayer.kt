package dev.theroben.lightcone.tv

import android.net.Uri
import android.os.Handler
import android.os.Looper
import android.view.View
import android.webkit.CookieManager
import androidx.annotation.OptIn
import androidx.media3.common.AudioAttributes
import androidx.media3.common.C
import androidx.media3.common.MediaItem
import androidx.media3.common.MimeTypes
import androidx.media3.common.PlaybackException
import androidx.media3.common.Player
import androidx.media3.common.TrackSelectionOverride
import androidx.media3.common.Tracks
import androidx.media3.common.VideoSize
import androidx.media3.common.util.UnstableApi
import androidx.media3.datasource.DefaultHttpDataSource
import androidx.media3.exoplayer.DefaultRenderersFactory
import androidx.media3.exoplayer.ExoPlayer
import androidx.media3.exoplayer.source.DefaultMediaSourceFactory
import androidx.media3.ui.AspectRatioFrameLayout
import androidx.media3.ui.PlayerView
import org.json.JSONObject

/**
 * Media3 / ExoPlayer under the page. The web player drives it through the bridge and draws its own
 * controls; this reports state back as 'lc:native' events (play, pause, buffering, playing, ready,
 * time, size, ended, error). Direct-played files keep all their tracks: audio and subtitle streams are
 * picked by their order in the file, as the server lists them. Audio goes out as passthrough (AC3,
 * E-AC3, DTS, TrueHD) when the TV or receiver takes it.
 */
@OptIn(UnstableApi::class)
class NativePlayer(
    private val activity: MainActivity,
    private val view: PlayerView,
    private val emit: (String) -> Unit,
) {
    private val main = Handler(Looper.getMainLooper())
    private var exo: ExoPlayer? = null
    private var audioOrder: Int? = null
    private var textOrder: Int = -1
    private var sideloaded = false
    private var everReady = false
    private val ticker = object : Runnable {
        override fun run() {
            send("time")
            main.postDelayed(this, 500)
        }
    }

    private val http = DefaultHttpDataSource.Factory()
        .setAllowCrossProtocolRedirects(true)
        .setUserAgent("LightconeTV/" + BuildConfig.VERSION_NAME)
        .setConnectTimeoutMs(15_000)
        .setReadTimeoutMs(30_000)

    private fun ensure(): ExoPlayer {
        exo?.let { return it }
        val renderers = DefaultRenderersFactory(activity)
            .setEnableDecoderFallback(true)
            .setExtensionRendererMode(DefaultRenderersFactory.EXTENSION_RENDERER_MODE_PREFER)
        val p = ExoPlayer.Builder(activity, renderers)
            .setMediaSourceFactory(DefaultMediaSourceFactory(http))
            .setAudioAttributes(AudioAttributes.Builder().setUsage(C.USAGE_MEDIA).setContentType(C.AUDIO_CONTENT_TYPE_MOVIE).build(), true)
            .setHandleAudioBecomingNoisy(true)
            .build()
        // Match the TV's refresh rate to the film where the system allows it (Android 11+).
        p.videoChangeFrameRateStrategy = C.VIDEO_CHANGE_FRAME_RATE_STRATEGY_ONLY_IF_SEAMLESS
        p.addListener(listener)
        view.player = p
        exo = p
        return p
    }

    fun open(url: String, start: Double, opts: JSONObject) = main.post {
        // The pairing cookie goes along, so the server knows this device (data sources made from now on).
        val cookie = CookieManager.getInstance().getCookie(url)
        http.setDefaultRequestProperties(if (cookie != null) mapOf("Cookie" to cookie) else emptyMap())
        val p = ensure()
        everReady = false
        audioOrder = if (opts.has("audioOrder") && !opts.isNull("audioOrder")) opts.optInt("audioOrder", -1).takeIf { it >= 0 } else null
        textOrder = if (opts.has("textOrder") && !opts.isNull("textOrder")) opts.optInt("textOrder", -1) else -1
        val sub = opts.optString("subtitleUrl").takeIf { it.isNotBlank() && it != "null" }
        sideloaded = sub != null
        val item = MediaItem.Builder().setUri(Uri.parse(url))
        if (url.contains(".m3u8")) item.setMimeType(MimeTypes.APPLICATION_M3U8)
        if (sub != null) {
            item.setSubtitleConfigurations(
                listOf(
                    MediaItem.SubtitleConfiguration.Builder(Uri.parse(sub))
                        .setMimeType(opts.optString("subtitleMime").ifBlank { MimeTypes.TEXT_SSA })
                        .setSelectionFlags(C.SELECTION_FLAG_DEFAULT or C.SELECTION_FLAG_FORCED)
                        .build(),
                ),
            )
        }
        p.trackSelectionParameters = p.trackSelectionParameters.buildUpon()
            .clearOverrides()
            .setTrackTypeDisabled(C.TRACK_TYPE_TEXT, !sideloaded && textOrder < 0)
            .build()
        p.setMediaItem(item.build(), (start * 1000).toLong().coerceAtLeast(0))
        p.prepare()
        view.visibility = View.VISIBLE
        main.removeCallbacks(ticker)
        main.post(ticker)
    }

    private val listener = object : Player.Listener {
        override fun onIsPlayingChanged(isPlaying: Boolean) {
            view.keepScreenOn = isPlaying
            if (isPlaying) send("playing")
        }

        override fun onPlayWhenReadyChanged(playWhenReady: Boolean, reason: Int) {
            send(if (playWhenReady) "play" else "pause")
        }

        override fun onPlaybackStateChanged(state: Int) {
            when (state) {
                Player.STATE_BUFFERING -> send("buffering")
                Player.STATE_READY -> if (!everReady) {
                    everReady = true
                    send("ready")
                }
                Player.STATE_ENDED -> send("ended")
                else -> {}
            }
        }

        override fun onVideoSizeChanged(videoSize: VideoSize) = send("size")

        override fun onTracksChanged(tracks: Tracks) {
            // Apply the picks the page asked for once the file's tracks are known.
            audioOrder?.let { pick(C.TRACK_TYPE_AUDIO, it) }
            if (!sideloaded && textOrder >= 0) pick(C.TRACK_TYPE_TEXT, textOrder)
        }

        override fun onPlayerError(error: PlaybackException) {
            val why = error.errorCodeName.removePrefix("ERROR_CODE_").lowercase().replace('_', ' ')
            send("error", "The TV couldn't play this ($why).")
        }
    }

    fun play() = main.post { exo?.play() }
    fun pause() = main.post { exo?.pause() }
    fun seek(seconds: Double) = main.post { exo?.seekTo((seconds * 1000).toLong().coerceAtLeast(0)) }

    fun stop() = main.post {
        main.removeCallbacks(ticker)
        exo?.stop()
        exo?.clearMediaItems()
        view.keepScreenOn = false
        view.visibility = View.GONE
    }

    fun pauseForBackground() = main.post { exo?.pause() }

    fun release() {
        main.removeCallbacks(ticker)
        exo?.release()
        exo = null
    }

    fun selectAudio(order: Int) = main.post {
        audioOrder = order
        pick(C.TRACK_TYPE_AUDIO, order)
    }

    fun selectText(order: Int) = main.post {
        textOrder = order
        sideloaded = false
        pick(C.TRACK_TYPE_TEXT, order)
    }

    fun setFill(fill: Boolean) = main.post {
        view.resizeMode = if (fill) AspectRatioFrameLayout.RESIZE_MODE_ZOOM else AspectRatioFrameLayout.RESIZE_MODE_FIT
    }

    /** Picks the n-th track group of a type in file order (-1 turns text off). */
    private fun pick(type: Int, order: Int) {
        val p = exo ?: return
        val groups = p.currentTracks.groups.filter { it.type == type }
        val params = p.trackSelectionParameters.buildUpon()
        if (order < 0 || order >= groups.size) {
            if (type == C.TRACK_TYPE_TEXT) params.setTrackTypeDisabled(C.TRACK_TYPE_TEXT, order < 0)
            p.trackSelectionParameters = params.build()
            return
        }
        val g = groups[order]
        if (!g.isSupported) return
        params.setTrackTypeDisabled(type, false)
            .setOverrideForType(TrackSelectionOverride(g.mediaTrackGroup, 0))
        p.trackSelectionParameters = params.build()
    }

    fun stateJson(type: String = "state", error: String? = null): String {
        val p = exo
        val o = JSONObject()
        o.put("type", type)
        if (p == null) {
            o.put("position", 0).put("duration", 0).put("buffered", 0).put("paused", true).put("state", "idle").put("width", 0).put("height", 0)
        } else {
            val dur = p.duration.takeIf { it != C.TIME_UNSET && it > 0 } ?: 0L
            o.put("position", p.currentPosition / 1000.0)
            o.put("duration", dur / 1000.0)
            o.put("buffered", p.bufferedPosition / 1000.0)
            o.put("paused", !p.playWhenReady)
            o.put(
                "state",
                when (p.playbackState) {
                    Player.STATE_BUFFERING -> "buffering"
                    Player.STATE_READY -> "ready"
                    Player.STATE_ENDED -> "ended"
                    else -> "idle"
                },
            )
            o.put("width", p.videoSize.width)
            o.put("height", p.videoSize.height)
        }
        if (error != null) o.put("error", error)
        return o.toString()
    }

    private fun send(type: String, error: String? = null) {
        emit(stateJson(type, error))
    }
}
