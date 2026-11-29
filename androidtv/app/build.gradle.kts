import java.io.File

plugins {
    id("com.android.application")
    id("org.jetbrains.kotlin.android")
}

// androidtv/VERSION ("0.1.0" or "0.1.0-test.3") is the single source of the app version.
val versionText = File(rootDir, "VERSION").readText().trim()
val versionCodeNumber: Int = run {
    // 0.1.0-test.3 -> 0_01_00_003 ; a release 0.1.0 -> 0_01_00_999 (newer than any of its tests)
    val m = Regex("""^(\d+)\.(\d+)\.(\d+)(?:-test\.(\d+))?$""").find(versionText)
        ?: error("androidtv/VERSION must look like 0.1.0 or 0.1.0-test.3")
    val (maj, min, pat, test) = m.destructured
    maj.toInt() * 10_000_000 + min.toInt() * 100_000 + pat.toInt() * 1_000 + (test.toIntOrNull() ?: 999)
}

android {
    namespace = "dev.theroben.lightcone.tv"
    compileSdk = 35

    defaultConfig {
        applicationId = "dev.theroben.lightcone.tv"
        minSdk = 24
        targetSdk = 35
        versionCode = versionCodeNumber
        versionName = versionText
        buildConfigField("String", "UPDATE_REPO", "\"TheRoben-Dev/Lightcone\"")
        buildConfigField("String", "TAG_PREFIX", "\"androidtv-v\"")
    }

    signingConfigs {
        create("release") {
            // CI passes the keystore through environment variables (a repository secret); local builds
            // fall back to the debug key.
            val path = System.getenv("LC_KEYSTORE")
            if (path != null && File(path).exists()) {
                storeFile = File(path)
                storePassword = System.getenv("LC_KEYSTORE_PASSWORD")
                keyAlias = System.getenv("LC_KEY_ALIAS") ?: "lightcone"
                keyPassword = System.getenv("LC_KEY_PASSWORD") ?: System.getenv("LC_KEYSTORE_PASSWORD")
            }
        }
    }

    buildTypes {
        release {
            isMinifyEnabled = true
            isShrinkResources = true
            proguardFiles(getDefaultProguardFile("proguard-android-optimize.txt"), "proguard-rules.pro")
            signingConfig = if (System.getenv("LC_KEYSTORE") != null) signingConfigs.getByName("release") else signingConfigs.getByName("debug")
        }
    }

    buildFeatures {
        buildConfig = true
    }

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
    kotlinOptions {
        jvmTarget = "17"
    }
    packaging {
        resources.excludes += "/META-INF/{AL2.0,LGPL2.1}"
    }
}

dependencies {
    val media3 = "1.5.1"
    implementation("androidx.media3:media3-exoplayer:$media3")
    implementation("androidx.media3:media3-exoplayer-hls:$media3")
    implementation("androidx.media3:media3-ui:$media3")
    implementation("androidx.webkit:webkit:1.12.1")
    implementation("androidx.core:core-ktx:1.13.1")
    implementation("androidx.appcompat:appcompat:1.7.0")
}

dependencies {
    testImplementation("junit:junit:4.13.2")
}
