# The JavaScript bridge is called by name from the web app.
-keepclassmembers class dev.theroben.lightcone.tv.Bridge {
    @android.webkit.JavascriptInterface <methods>;
}
-keepattributes JavascriptInterface
