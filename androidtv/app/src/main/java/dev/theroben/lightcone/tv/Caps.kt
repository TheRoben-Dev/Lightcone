package dev.theroben.lightcone.tv

import android.content.Context
import android.hardware.display.DisplayManager
import android.media.MediaCodecList
import android.os.Build
import android.view.Display
import androidx.annotation.OptIn
import androidx.media3.common.C
import androidx.media3.common.util.UnstableApi
import androidx.media3.exoplayer.audio.AudioCapabilities
import org.json.JSONObject

/**
 * What this TV can play, sent to the server with each play request so it direct plays whenever it can:
 * hardware video decoders (HEVC, AV1, Dolby Vision), HDR on the display, and audio the TV decodes or
 * passes through to a soundbar / receiver over HDMI (AC3, E-AC3, DTS, TrueHD).
 */
object Caps {
    @OptIn(UnstableApi::class)
    fun json(context: Context): String {
        val codecs = MediaCodecList(MediaCodecList.REGULAR_CODECS).codecInfos.filter { !it.isEncoder }
        fun decoder(mime: String, hardwareOnly: Boolean) = codecs.any { info ->
            info.supportedTypes.any { it.equals(mime, ignoreCase = true) } && (!hardwareOnly || hardware(info))
        }
        @Suppress("DEPRECATION")
        val audio = AudioCapabilities.getCapabilities(context)
        fun audioOk(encoding: Int, mime: String) = audio.supportsEncoding(encoding) || decoder(mime, false)

        val display = (context.getSystemService(Context.DISPLAY_SERVICE) as DisplayManager).getDisplay(Display.DEFAULT_DISPLAY)
        val hdrTypes = if (Build.VERSION.SDK_INT >= 24) display?.hdrCapabilities?.supportedHdrTypes ?: IntArray(0) else IntArray(0)

        return JSONObject()
            .put("hls", true)
            .put("hevc", decoder("video/hevc", true))
            .put("av1", decoder("video/av01", true))
            .put("hdr", hdrTypes.isNotEmpty())
            .put("dolbyVision", decoder("video/dolby-vision", false))
            .put("ac3", audioOk(C.ENCODING_AC3, "audio/ac3"))
            .put("eac3", audioOk(C.ENCODING_E_AC3, "audio/eac3"))
            .put("dts", audioOk(C.ENCODING_DTS, "audio/vnd.dts"))
            .put("trueHd", audioOk(C.ENCODING_DOLBY_TRUEHD, "audio/true-hd"))
            .put("flac", true)
            .put("opus", true)
            .put("mkv", true)
            .put("tracks", true)
            .toString()
    }

    private fun hardware(info: android.media.MediaCodecInfo): Boolean {
        if (Build.VERSION.SDK_INT >= 29) return info.isHardwareAccelerated
        val n = info.name.lowercase()
        return !(n.startsWith("omx.google.") || n.startsWith("c2.android.") || n.contains(".sw."))
    }
}
