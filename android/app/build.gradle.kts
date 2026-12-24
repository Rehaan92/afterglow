plugins {
    id("com.android.application")
    id("org.jetbrains.kotlin.android")
}

android {
    namespace = "io.github.rehaan92.afterglow"
    compileSdk = 35

    defaultConfig {
        applicationId = "io.github.rehaan92.afterglow"
        minSdk = 26                 // Android 8
        targetSdk = 35
        versionCode = 1
        versionName = "1.0.0"
    }
    // Only GitHub's release job (and its rehearsal with a throwaway key) signs the app; see android.yml.
    val keyFile = System.getenv("AFTERGLOW_KEY_FILE")
    if (keyFile != null) {
        signingConfigs.create("release") {
            storeFile = file(keyFile)
            storeType = "pkcs12"
            storePassword = System.getenv("AFTERGLOW_KEY_PASSWORD")
            keyAlias = "afterglow"
            keyPassword = storePassword
        }
        buildTypes.getByName("release").signingConfig = signingConfigs.getByName("release")
    }
    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
    kotlinOptions { jvmTarget = "17" }
    lint { checkReleaseBuilds = false }
    // The dependency list Google can read from an APK is encrypted; leave it out so the file hides nothing.
    dependenciesInfo { includeInApk = false; includeInBundle = false }
}

// The app itself uses only what is built into Android.
dependencies { testImplementation("junit:junit:4.13.2") }
