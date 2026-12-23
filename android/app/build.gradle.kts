plugins {
    alias(libs.plugins.android.application)
    alias(libs.plugins.kotlin.compose)
}

android {
    namespace = "com.example.objecttracker"
    compileSdk {
        version = release(37)
    }

    defaultConfig {
        applicationId = "com.example.objecttracker"
        minSdk = 24
        targetSdk = 37
        versionCode = 1
        versionName = "1.0"
        // Your own ARCore API key: put ARCORE_API_KEY=... in ~/.gradle/gradle.properties (never in Git).
        manifestPlaceholders["ARCORE_API_KEY"] = providers.gradleProperty("ARCORE_API_KEY").getOrElse("")

        testInstrumentationRunner = "androidx.test.runner.AndroidJUnitRunner"
    }

    buildTypes {
        release {
            optimization {
                enable = true
                packageScope = setOf("androidx.**", "kotlin.**", "kotlinx.**")
            }
        }
    }
    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_11
        targetCompatibility = JavaVersion.VERSION_11
    }
    buildFeatures {
        compose = true
    }
}

dependencies {
    implementation(platform(libs.androidx.compose.bom))
    implementation(libs.androidx.activity.compose)
    implementation(libs.androidx.compose.material3)
    implementation(libs.androidx.compose.ui)
    implementation(libs.androidx.compose.ui.graphics)
    implementation(libs.androidx.compose.ui.tooling.preview)
    implementation(libs.androidx.core.ktx)
    implementation(libs.androidx.lifecycle.runtime.ktx)
    testImplementation(libs.junit)
    androidTestImplementation(platform(libs.androidx.compose.bom))
    androidTestImplementation(libs.androidx.compose.ui.test.junit4)
    androidTestImplementation(libs.androidx.espresso.core)
    androidTestImplementation(libs.androidx.junit)
    debugImplementation(libs.androidx.compose.ui.test.manifest)
    debugImplementation(libs.androidx.compose.ui.tooling)

    implementation("androidx.camera:camera-core:1.4.2")
    implementation("androidx.camera:camera-camera2:1.4.2")
    implementation("androidx.camera:camera-view:1.4.2")
    implementation("androidx.camera:camera-lifecycle:1.4.2")
    implementation("com.google.ar:core:1.53.0")
    // Required by the ARCore Geospatial API (fused location provider)
    implementation("com.google.android.gms:play-services-location:21.3.0")
    implementation("com.google.mlkit:image-labeling:17.0.9")
    implementation("org.tensorflow:tensorflow-lite:2.17.0")

}