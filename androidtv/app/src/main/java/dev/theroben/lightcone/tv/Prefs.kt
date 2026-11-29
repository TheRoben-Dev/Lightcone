package dev.theroben.lightcone.tv

import android.content.Context

object Prefs {
    private fun p(c: Context) = c.getSharedPreferences("lightcone", Context.MODE_PRIVATE)

    fun server(c: Context): String? = p(c).getString("server", null)
    fun setServer(c: Context, url: String?) = p(c).edit().putString("server", url).apply()

    fun lastError(c: Context): String? = p(c).getString("lastError", null)
    fun setLastError(c: Context, e: String?) = p(c).edit().putString("lastError", e).apply()

    /** Test builds: on by default when this install is itself a test build. */
    fun testChannel(c: Context): Boolean = p(c).getBoolean("testChannel", BuildConfig.VERSION_NAME.contains("-test."))
    fun setTestChannel(c: Context, on: Boolean) = p(c).edit().putBoolean("testChannel", on).apply()

    fun pendingApk(c: Context): String? = p(c).getString("pendingApk", null)
    fun setPendingApk(c: Context, path: String?) = p(c).edit().putString("pendingApk", path).apply()
}
