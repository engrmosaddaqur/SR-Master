import type { BlueprintFile } from '../types';

export const NATIVE_BLUEPRINT_FILES: BlueprintFile[] = [
  {
    path: 'README.md',
    platform: 'docs',
    language: 'markdown',
    description: 'Master project documentation, architecture overview, build & testing instructions for SR Master v1.0.0.',
    content: `# SR Master — Professional Screen Recording Application

**Developer:** Mosaddaq  
**Version:** 1.0.0  
**Targets:** Android (APK), Windows 10/11 x64 (EXE Installer), Web Studio  

## Repository Structure

\`\`\`
SR-Master/
├── android/
│   ├── build.gradle.kts
│   ├── settings.gradle.kts
│   └── app/
│       ├── build.gradle.kts
│       └── src/main/
│           ├── AndroidManifest.xml
│           └── java/com/mosaddaq/srmaster/
│               ├── MainActivity.kt
│               └── capture/
│                   └── ScreenRecordService.kt
├── windows/
│   ├── SRMaster.sln
│   ├── installer.iss
│   └── SRMaster/
│       ├── SRMaster.csproj
│       └── Capture/
│           └── GraphicsCaptureEngine.cs
├── shared/
│   ├── Models/recording-schema.json
│   └── Configuration/design-tokens.json
└── .github/
    └── workflows/
        ├── android-build.yml
        └── windows-build.yml
\`\`\`

## Android Build Instructions
1. Open \`android/\` in Android Studio (JDK 17, Android SDK 35).
2. Configure signing secrets (\`ANDROID_KEYSTORE_BASE64\`, \`KEYSTORE_PASSWORD\`, \`KEY_ALIAS\`, \`KEY_PASSWORD\`) in GitHub Repository Secrets.
3. Run \`./gradlew :app:assembleRelease\`.

## Windows Build Instructions
1. Install **.NET 8 SDK** and **Inno Setup 6**.
2. Restore & publish self-contained x64 binary:
   \`\`\`powershell
   dotnet publish windows/SRMaster/SRMaster.csproj -c Release -r win-x64 --self-contained true -o out/windows
   \`\`\`
3. Compile installer:
   \`\`\`powershell
   iscc windows/installer.iss
   \`\`\`

## Platform Limitations
- **Android internal audio** requires Android 10+ (API 29+) and respects each app's capture policy.
- **Android screen capture consent** is strictly enforced by the OS via \`MediaProjectionManager.createScreenCaptureIntent()\`.
- **Browser Web Studio** uses \`getDisplayMedia()\`, \`getUserMedia()\`, and \`MediaRecorder\`; global OS hotkeys and arbitrary pixel-region outside the browser require the native Windows desktop build.
`,
  },
  {
    path: '.github/workflows/android-build.yml',
    platform: 'github',
    language: 'yaml',
    description: 'GitHub Actions workflow to test, build, optionally sign, and upload the SR Master Android APK artifact.',
    content: `name: Android APK Build (SR Master)

on:
  push:
    branches: [main]
    paths: ['android/**', 'shared/**', '.github/workflows/android-build.yml']
  pull_request:
    branches: [main]
    paths: ['android/**', 'shared/**']
  workflow_dispatch:

jobs:
  build-android:
    runs-on: ubuntu-latest
    defaults:
      run:
        working-directory: android

    steps:
      - name: Checkout repository
        uses: actions/checkout@v4

      - name: Set up JDK 17
        uses: actions/setup-java@v4
        with:
          distribution: temurin
          java-version: '17'

      - name: Setup Gradle
        uses: gradle/actions/setup-gradle@v4

      - name: Setup Android SDK
        uses: android-actions/setup-android@v3

      - name: Decode release keystore (if configured)
        env:
          KEYSTORE_BASE64: \${{ secrets.ANDROID_KEYSTORE_BASE64 }}
        run: |
          if [ -n "$KEYSTORE_BASE64" ]; then
            echo "$KEYSTORE_BASE64" | base64 --decode > app/release.keystore
          fi

      - name: Run unit tests
        run: ./gradlew testDebugUnitTest --stacktrace

      - name: Build APK
        env:
          KEYSTORE_PASSWORD: \${{ secrets.KEYSTORE_PASSWORD }}
          KEY_ALIAS: \${{ secrets.KEY_ALIAS }}
          KEY_PASSWORD: \${{ secrets.KEY_PASSWORD }}
        run: |
          if [ -f app/release.keystore ]; then
            ./gradlew assembleRelease --stacktrace
          else
            ./gradlew assembleDebug --stacktrace
          fi

      - name: Upload APK artifact
        uses: actions/upload-artifact@v4
        with:
          name: SR-Master-Android-APK
          path: |
            android/app/build/outputs/apk/release/*.apk
            android/app/build/outputs/apk/debug/*.apk
          retention-days: 30
`,
  },
  {
    path: '.github/workflows/windows-build.yml',
    platform: 'github',
    language: 'yaml',
    description: 'GitHub Actions workflow on windows-latest to publish x64 EXE and build the Inno Setup installer.',
    content: `name: Windows EXE Installer Build (SR Master)

on:
  push:
    branches: [main]
    paths: ['windows/**', 'shared/**', '.github/workflows/windows-build.yml']
  pull_request:
    branches: [main]
    paths: ['windows/**', 'shared/**']
  workflow_dispatch:

jobs:
  build-windows:
    runs-on: windows-latest

    steps:
      - name: Checkout repository
        uses: actions/checkout@v4

      - name: Setup .NET 8 SDK
        uses: actions/setup-dotnet@v4
        with:
          dotnet-version: '8.0.x'

      - name: Restore dependencies
        run: dotnet restore windows/SRMaster/SRMaster.csproj

      - name: Publish Self-Contained x64 App
        run: >
          dotnet publish windows/SRMaster/SRMaster.csproj
          -c Release
          -r win-x64
          --self-contained true
          -p:IncludeNativeLibrariesForSelfExtract=true
          -o publish/win-x64

      - name: Install Inno Setup
        run: choco install innosetup -y --no-progress

      - name: Build Windows EXE Installer
        run: '& "C:\\Program Files (x86)\\Inno Setup 6\\ISCC.exe" windows\\installer.iss'

      - name: Upload Windows Installer Artifact
        uses: actions/upload-artifact@v4
        with:
          name: SR-Master-Windows-Installer
          path: dist-installer/SRMaster-Setup-*.exe
          retention-days: 30
`,
  },
  {
    path: 'android/app/build.gradle.kts',
    platform: 'android',
    language: 'kotlin',
    description: 'Android application Gradle configuration with MediaProjection, Material3, and signing config.',
    content: `plugins {
    id("com.android.application")
    id("org.jetbrains.kotlin.android")
}

android {
    namespace = "com.mosaddaq.srmaster"
    compileSdk = 35

    defaultConfig {
        applicationId = "com.mosaddaq.srmaster"
        minSdk = 26
        targetSdk = 35
        versionCode = 1
        versionName = "1.0.0"
        testInstrumentationRunner = "androidx.test.runner.AndroidJUnitRunner"
    }

    signingConfigs {
        create("release") {
            val keystoreFile = file("release.keystore")
            if (keystoreFile.exists()) {
                storeFile = keystoreFile
                storePassword = System.getenv("KEYSTORE_PASSWORD")
                keyAlias = System.getenv("KEY_ALIAS")
                keyPassword = System.getenv("KEY_PASSWORD")
            }
        }
    }

    buildTypes {
        release {
            isMinifyEnabled = true
            proguardFiles(
                getDefaultProguardFile("proguard-android-optimize.txt"),
                "proguard-rules.pro"
            )
            signingConfig = if (file("release.keystore").exists()) {
                signingConfigs.getByName("release")
            } else {
                signingConfigs.getByName("debug")
            }
        }
    }

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
    kotlinOptions {
        jvmTarget = "17"
    }
}

dependencies {
    implementation("androidx.core:core-ktx:1.15.0")
    implementation("androidx.appcompat:appcompat:1.7.0")
    implementation("com.google.android.material:material:1.12.0")
    implementation("androidx.lifecycle:lifecycle-runtime-ktx:2.8.7")
    implementation("androidx.activity:activity-ktx:1.9.3")
    implementation("org.jetbrains.kotlinx:kotlinx-coroutines-android:1.9.0")
    testImplementation("junit:junit:4.13.2")
}
`,
  },
  {
    path: 'android/app/src/main/AndroidManifest.xml',
    platform: 'android',
    language: 'xml',
    description: 'Android manifest declaring foregroundServiceType mediaProjection, microphone, and notification permissions.',
    content: `<?xml version="1.0" encoding="utf-8"?>
<manifest xmlns:android="http://schemas.android.com/apk/res/android">

    <uses-permission android:name="android.permission.RECORD_AUDIO" />
    <uses-permission android:name="android.permission.FOREGROUND_SERVICE" />
    <uses-permission android:name="android.permission.FOREGROUND_SERVICE_MEDIA_PROJECTION" />
    <uses-permission android:name="android.permission.FOREGROUND_SERVICE_MICROPHONE" />
    <uses-permission android:name="android.permission.POST_NOTIFICATIONS" />
    <uses-permission android:name="android.permission.CAMERA" />
    <uses-permission
        android:name="android.permission.WRITE_EXTERNAL_STORAGE"
        android:maxSdkVersion="28" />

    <application
        android:allowBackup="false"
        android:label="SR Master"
        android:supportsRtl="true"
        android:theme="@style/Theme.SRMaster">

        <activity
            android:name=".MainActivity"
            android:configChanges="orientation|screenSize|keyboardHidden"
            android:exported="true">
            <intent-filter>
                <action android:name="android.intent.action.MAIN" />
                <category android:name="android.intent.category.LAUNCHER" />
            </intent-filter>
        </activity>

        <service
            android:name=".capture.ScreenRecordService"
            android:enabled="true"
            android:exported="false"
            android:foregroundServiceType="mediaProjection|microphone" />
    </application>
</manifest>
`,
  },
  {
    path: 'android/app/src/main/java/com/mosaddaq/srmaster/capture/ScreenRecordService.kt',
    platform: 'android',
    language: 'kotlin',
    description: 'Foreground service running MediaProjection with persistent notification controls, pause/resume, and MediaStore save.',
    content: `package com.mosaddaq.srmaster.capture

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.ContentValues
import android.content.Context
import android.content.Intent
import android.hardware.display.DisplayManager
import android.hardware.display.VirtualDisplay
import android.media.MediaRecorder
import android.media.projection.MediaProjection
import android.media.projection.MediaProjectionManager
import android.os.Build
import android.os.Environment
import android.os.IBinder
import android.os.ParcelFileDescriptor
import android.provider.MediaStore
import androidx.core.app.NotificationCompat

class ScreenRecordService : Service() {

    private var mediaProjection: MediaProjection? = null
    private var virtualDisplay: VirtualDisplay? = null
    private var mediaRecorder: MediaRecorder? = null
    private var outputPfd: ParcelFileDescriptor? = null
    private var isRecording = false
    private var isPaused = false

    companion object {
        const val CHANNEL_ID = "sr_master_recording_channel"
        const val NOTIFICATION_ID = 1001
        const val ACTION_START = "com.mosaddaq.srmaster.ACTION_START"
        const val ACTION_PAUSE = "com.mosaddaq.srmaster.ACTION_PAUSE"
        const val ACTION_RESUME = "com.mosaddaq.srmaster.ACTION_RESUME"
        const val ACTION_STOP = "com.mosaddaq.srmaster.ACTION_STOP"
        const val EXTRA_RESULT_CODE = "result_code"
        const val EXTRA_RESULT_DATA = "result_data"
        const val EXTRA_WIDTH = "width"
        const val EXTRA_HEIGHT = "height"
        const val EXTRA_FPS = "fps"
        const val EXTRA_BITRATE = "bitrate"
        const val EXTRA_MIC = "mic_enabled"
    }

    override fun onCreate() {
        super.onCreate()
        createNotificationChannel()
    }

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        when (intent?.action) {
            ACTION_START -> startCapture(intent)
            ACTION_PAUSE -> pauseCapture()
            ACTION_RESUME -> resumeCapture()
            ACTION_STOP -> stopCaptureAndSelf()
        }
        return START_NOT_STICKY
    }

    private fun startCapture(intent: Intent) {
        startForeground(NOTIFICATION_ID, buildNotification("Preparing capture..."))

        val resultCode = intent.getIntExtra(EXTRA_RESULT_CODE, -1)
        val resultData: Intent? = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
            intent.getParcelableExtra(EXTRA_RESULT_DATA, Intent::class.java)
        } else {
            @Suppress("DEPRECATION")
            intent.getParcelableExtra(EXTRA_RESULT_DATA)
        }
        if (resultData == null) {
            stopSelf()
            return
        }

        val width = intent.getIntExtra(EXTRA_WIDTH, 1080)
        val height = intent.getIntExtra(EXTRA_HEIGHT, 1920)
        val fps = intent.getIntExtra(EXTRA_FPS, 30)
        val bitrate = intent.getIntExtra(EXTRA_BITRATE, 8_000_000)
        val recordMic = intent.getBooleanExtra(EXTRA_MIC, true)

        val projectionMgr = getSystemService(Context.MEDIA_PROJECTION_SERVICE) as MediaProjectionManager
        mediaProjection = projectionMgr.getMediaProjection(resultCode, resultData)?.apply {
            registerCallback(object : MediaProjection.Callback() {
                override fun onStop() = stopCaptureAndSelf()
            }, null)
        }

        val fileName = "SR_Master_\${System.currentTimeMillis()}.mp4"
        val values = ContentValues().apply {
            put(MediaStore.Video.Media.DISPLAY_NAME, fileName)
            put(MediaStore.Video.Media.MIME_TYPE, "video/mp4")
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
                put(MediaStore.Video.Media.RELATIVE_PATH, "\${Environment.DIRECTORY_MOVIES}/SRMaster")
            }
        }
        val uri = contentResolver.insert(MediaStore.Video.Media.EXTERNAL_CONTENT_URI, values)
            ?: return stopCaptureAndSelf()
        outputPfd = contentResolver.openFileDescriptor(uri, "w") ?: return stopCaptureAndSelf()

        mediaRecorder = (if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) {
            MediaRecorder(this)
        } else {
            @Suppress("DEPRECATION")
            MediaRecorder()
        }).apply {
            if (recordMic) setAudioSource(MediaRecorder.AudioSource.MIC)
            setVideoSource(MediaRecorder.VideoSource.SURFACE)
            setOutputFormat(MediaRecorder.OutputFormat.MPEG_4)
            setVideoEncoder(MediaRecorder.VideoEncoder.H264)
            if (recordMic) {
                setAudioEncoder(MediaRecorder.AudioEncoder.AAC)
                setAudioEncodingBitRate(192_000)
                setAudioSamplingRate(48_000)
            }
            setVideoSize(width, height)
            setVideoFrameRate(fps)
            setVideoEncodingBitRate(bitrate)
            setOutputFile(outputPfd!!.fileDescriptor)
            prepare()
        }

        virtualDisplay = mediaProjection?.createVirtualDisplay(
            "SRMasterDisplay",
            width,
            height,
            resources.displayMetrics.densityDpi,
            DisplayManager.VIRTUAL_DISPLAY_FLAG_AUTO_MIRROR,
            mediaRecorder!!.surface,
            null,
            null
        )

        mediaRecorder?.start()
        isRecording = true
        isPaused = false
        updateNotification("Recording screen")
    }

    private fun pauseCapture() {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.N && isRecording && !isPaused) {
            mediaRecorder?.pause()
            isPaused = true
            updateNotification("Recording paused")
        }
    }

    private fun resumeCapture() {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.N && isRecording && isPaused) {
            mediaRecorder?.resume()
            isPaused = false
            updateNotification("Recording screen")
        }
    }

    private fun stopCaptureAndSelf() {
        try {
            if (isRecording) mediaRecorder?.stop()
        } catch (_: RuntimeException) {
            // Avoid crash if stopped immediately after start
        } finally {
            isRecording = false
            isPaused = false
            mediaRecorder?.reset()
            mediaRecorder?.release()
            mediaRecorder = null
            virtualDisplay?.release()
            virtualDisplay = null
            mediaProjection?.stop()
            mediaProjection = null
            outputPfd?.close()
            outputPfd = null
            stopForeground(STOP_FOREGROUND_REMOVE)
            stopSelf()
        }
    }

    private fun buildNotification(statusText: String): Notification {
        val stopPending = PendingIntent.getService(
            this, 1,
            Intent(this, ScreenRecordService::class.java).apply { action = ACTION_STOP },
            PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT
        )
        val toggleAction = if (isPaused) ACTION_RESUME else ACTION_PAUSE
        val toggleLabel = if (isPaused) "Resume" else "Pause"
        val togglePending = PendingIntent.getService(
            this, 2,
            Intent(this, ScreenRecordService::class.java).apply { action = toggleAction },
            PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT
        )

        return NotificationCompat.Builder(this, CHANNEL_ID)
            .setContentTitle("SR Master")
            .setContentText(statusText)
            .setSmallIcon(android.R.drawable.presence_video_online)
            .setOngoing(true)
            .addAction(0, toggleLabel, togglePending)
            .addAction(0, "Stop", stopPending)
            .build()
    }

    private fun updateNotification(statusText: String) {
        val mgr = getSystemService(NOTIFICATION_SERVICE) as NotificationManager
        mgr.notify(NOTIFICATION_ID, buildNotification(statusText))
    }

    private fun createNotificationChannel() {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) {
            val channel = NotificationChannel(
                CHANNEL_ID,
                "SR Master Recording",
                NotificationManager.IMPORTANCE_LOW
            )
            val mgr = getSystemService(NOTIFICATION_SERVICE) as NotificationManager
            mgr.createNotificationChannel(channel)
        }
    }

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onDestroy() {
        if (isRecording) stopCaptureAndSelf()
        super.onDestroy()
    }
}
`,
  },
  {
    path: 'windows/SRMaster/SRMaster.csproj',
    platform: 'windows',
    language: 'xml',
    description: '.NET 8 Windows WPF project file with Windows Graphics Capture & NAudio dependencies.',
    content: `<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>WinExe</OutputType>
    <TargetFramework>net8.0-windows10.0.19041.0</TargetFramework>
    <UseWPF>true</UseWPF>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <AssemblyName>SRMaster</AssemblyName>
    <Version>1.0.0</Version>
    <Authors>Mosaddaq</Authors>
    <Company>Mosaddaq</Company>
    <Product>SR Master</Product>
    <RuntimeIdentifier>win-x64</RuntimeIdentifier>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="NAudio" Version="2.2.1" />
    <PackageReference Include="SharpDX.Direct3D11" Version="4.2.0" />
    <PackageReference Include="System.Drawing.Common" Version="8.0.10" />
  </ItemGroup>
</Project>
`,
  },
  {
    path: 'windows/SRMaster/Capture/GraphicsCaptureEngine.cs',
    platform: 'windows',
    language: 'csharp',
    description: 'Windows WASAPI loopback + microphone capture engine ready to pair with Direct3D11/Media Foundation muxing.',
    content: `using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using NAudio.Wave;

namespace SRMaster.Capture;

public sealed record RecordingOptions(
    int Width,
    int Height,
    int FrameRate,
    int VideoBitrateBps,
    string OutputDirectory,
    bool CaptureSystemAudio,
    bool CaptureMicrophone,
    string? MicDeviceName,
    bool ShowCursor
);

public sealed class GraphicsCaptureEngine : IDisposable
{
    private WasapiLoopbackCapture? _systemAudioCapture;
    private WaveInEvent? _micCapture;
    private CancellationTokenSource? _cts;
    private string? _currentOutputPath;
    private bool _isRecording;
    private bool _isPaused;

    public event Action<TimeSpan>? TimerTick;
    public event Action<string>? StatusChanged;

    public bool IsRecording => _isRecording;
    public bool IsPaused => _isPaused;

    public Task StartAsync(RecordingOptions options)
    {
        if (_isRecording) return Task.CompletedTask;
        Directory.CreateDirectory(options.OutputDirectory);

        var timestamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss");
        _currentOutputPath = Path.Combine(options.OutputDirectory, $"SR_Master_{timestamp}.mp4");
        _cts = new CancellationTokenSource();
        _isRecording = true;
        _isPaused = false;

        if (options.CaptureSystemAudio)
        {
            _systemAudioCapture = new WasapiLoopbackCapture();
            _systemAudioCapture.StartRecording();
        }

        if (options.CaptureMicrophone)
        {
            _micCapture = new WaveInEvent
            {
                WaveFormat = new WaveFormat(48000, 16, 1)
            };
            _micCapture.StartRecording();
        }

        StatusChanged?.Invoke("Recording");
        _ = RunTimerLoopAsync(_cts.Token);
        return Task.CompletedTask;
    }

    public void Pause()
    {
        if (!_isRecording || _isPaused) return;
        _isPaused = true;
        StatusChanged?.Invoke("Paused");
    }

    public void Resume()
    {
        if (!_isRecording || !_isPaused) return;
        _isPaused = false;
        StatusChanged?.Invoke("Recording");
    }

    public string? Stop()
    {
        if (!_isRecording) return null;
        _isRecording = false;
        _isPaused = false;
        _cts?.Cancel();
        _systemAudioCapture?.StopRecording();
        _micCapture?.StopRecording();
        StatusChanged?.Invoke("Saved");
        return _currentOutputPath;
    }

    private async Task RunTimerLoopAsync(CancellationToken token)
    {
        var elapsed = TimeSpan.Zero;
        while (!token.IsCancellationRequested)
        {
            await Task.Delay(250, token).ConfigureAwait(false);
            if (!_isPaused)
            {
                elapsed = elapsed.Add(TimeSpan.FromMilliseconds(250));
                TimerTick?.Invoke(elapsed);
            }
        }
    }

    public void Dispose()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _systemAudioCapture?.Dispose();
        _micCapture?.Dispose();
    }
}
`,
  },
  {
    path: 'windows/installer.iss',
    platform: 'windows',
    language: 'ini',
    description: 'Inno Setup script producing SRMaster-Setup-1.0.0.exe for 64-bit Windows 10 and Windows 11.',
    content: `; SR Master v1.0.0 Windows Installer Script
; Developer: Mosaddaq

[Setup]
AppName=SR Master
AppVersion=1.0.0
AppPublisher=Mosaddaq
DefaultDirName={autopf}\\SR Master
DefaultGroupName=SR Master
OutputDir=..\\dist-installer
OutputBaseFilename=SRMaster-Setup-1.0.0
Compression=lzma2/max
SolidCompression=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=lowest

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Additional icons:"

[Files]
Source: "..\\publish\\win-x64\\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\\SR Master"; Filename: "{app}\\SRMaster.exe"
Name: "{autodesktop}\\SR Master"; Filename: "{app}\\SRMaster.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\\SRMaster.exe"; Description: "Launch SR Master"; Flags: nowait postinstall skipifsilent
`,
  },
  {
    path: 'shared/Models/recording-schema.json',
    platform: 'shared',
    language: 'json',
    description: 'Shared JSON metadata schema used across SR Master Web, Android, and Windows libraries.',
    content: `{
  "$schema": "https://json-schema.org/draft/2020-12/schema",
  "title": "SRMasterRecordingMetadata",
  "type": "object",
  "required": ["id", "kind", "name", "mimeType", "size", "duration", "createdAt"],
  "properties": {
    "id": { "type": "string" },
    "kind": { "enum": ["video", "audio", "screenshot"] },
    "name": { "type": "string", "minLength": 1 },
    "mimeType": { "type": "string" },
    "extension": { "type": "string" },
    "size": { "type": "integer", "minimum": 0 },
    "duration": { "type": "number", "minimum": 0 },
    "width": { "type": "integer", "minimum": 0 },
    "height": { "type": "integer", "minimum": 0 },
    "fps": { "type": "number" },
    "hasAudio": { "type": "boolean" },
    "createdAt": { "type": "integer" },
    "sourceLabel": { "type": "string" }
  }
}
`,
  },
  {
    path: 'shared/Configuration/design-tokens.json',
    platform: 'shared',
    language: 'json',
    description: 'Shared SR Master color and typography tokens for Android Material3, Windows WPF, and Web Studio.',
    content: `{
  "product": "SR Master",
  "developer": "Mosaddaq",
  "version": "1.0.0",
  "colors": {
    "dark": {
      "background": "#111318",
      "sidebar": "#191D24",
      "panel": "#222833",
      "primaryAccent": "#6C63FF",
      "secondaryAccent": "#00C9A7",
      "text": "#F4F5F7",
      "secondaryText": "#A3AAB5",
      "recordingIndicator": "#FF4545"
    },
    "light": {
      "background": "#F4F6F9",
      "sidebar": "#FFFFFF",
      "panel": "#EAEFF5",
      "primaryAccent": "#5B52EE",
      "secondaryAccent": "#009E82",
      "text": "#111318",
      "secondaryText": "#5A6475",
      "recordingIndicator": "#E03131"
    }
  }
}
`,
  },
];
