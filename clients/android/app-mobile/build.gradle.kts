plugins {
    alias(libs.plugins.android.application)
    alias(libs.plugins.compose.compiler)
}

val releaseKeyFile = providers.environmentVariable("JULARR_ANDROID_KEYSTORE").orNull

android {
    namespace = "de.juloc.jularr"
    compileSdk = 36

    defaultConfig {
        applicationId = "de.juloc.jularr"
        minSdk = 26
        targetSdk = 36
        versionCode = 1
        versionName = "0.1.0-dev"
    }

    signingConfigs {
        if (!releaseKeyFile.isNullOrBlank()) {
            create("production") {
                storeFile = file(releaseKeyFile)
                storePassword = providers.environmentVariable("JULARR_ANDROID_STORE_PASSWORD").get()
                keyAlias = providers.environmentVariable("JULARR_ANDROID_KEY_ALIAS").get()
                keyPassword = providers.environmentVariable("JULARR_ANDROID_KEY_PASSWORD").get()
            }
        }
    }

    buildTypes {
        getByName("release") {
            // R8 makes Compose start and scroll noticeably faster and shrinks the APK.
            isMinifyEnabled = true
            isShrinkResources = true
            proguardFiles(getDefaultProguardFile("proguard-android-optimize.txt"), "proguard-rules.pro")
            if (!releaseKeyFile.isNullOrBlank()) {
                signingConfig = signingConfigs.getByName("production")
            }
        }
        // The release as it runs, signed with the debug key: to try on a phone without the release key.
        create("preview") {
            initWith(getByName("release"))
            isDebuggable = false
            signingConfig = signingConfigs.getByName("debug")
            matchingFallbacks += "release"
        }
    }

    buildFeatures {
        compose = true
        // Self-update (#490) compares BuildConfig.VERSION_NAME against the latest GitHub release.
        buildConfig = true
    }

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
}

// See settings.gradle.kts: core-tts-sherpa (the sherpa-onnx offline-neural runtime) only
// exists in the build when this property is set, because it depends on a manually
// downloaded AAR that is not part of this repository.
val neuralTtsEnabled = providers.gradleProperty("jularrNeuralTtsEnabled")
    .getOrElse("false")
    .toBoolean()

dependencies {
    implementation(project(":core-api"))
    implementation(project(":core-app"))
    implementation(project(":core-model"))
    implementation(project(":core-player"))
    implementation(project(":core-design"))
    implementation(project(":core-tts"))
    implementation(project(":core-update"))
    if (neuralTtsEnabled) {
        implementation(project(":core-tts-sherpa"))
    }

    implementation(platform(libs.androidx.compose.bom))
    implementation(libs.androidx.core.ktx)
    implementation(libs.androidx.activity.compose)
    implementation(libs.androidx.compose.ui)
    implementation(libs.androidx.compose.foundation)
    implementation(libs.androidx.material3)
    implementation("androidx.compose.material:material-icons-extended")
    implementation(libs.androidx.compose.ui.tooling.preview)
    implementation("androidx.media3:media3-ui:1.11.1")
    // Already packaged through core-player; the player needs the failed format and the headphone rule.
    implementation(libs.androidx.media3.exoplayer)
    implementation("org.jetbrains.kotlinx:kotlinx-coroutines-android:1.10.2")
    implementation(libs.androidx.work.runtime)
    implementation("io.coil-kt.coil3:coil-compose:3.5.0")
    implementation("io.coil-kt.coil3:coil-network-okhttp:3.5.0")

    testImplementation(libs.junit)
    // Real org.json for JVM unit tests of the offline state codec (android.jar only ships stubs).
    testImplementation(libs.org.json)
    debugImplementation(libs.androidx.compose.ui.tooling)
}


tasks.matching { it.name == "lintDebug" }.configureEach {
    dependsOn("testDebugUnitTest")
}

