import type { BlueprintFile } from '../types';

import androidBuildYml from '../../.github/workflows/android-build.yml?raw';
import windowsBuildYml from '../../.github/workflows/windows-build.yml?raw';
import releaseYml from '../../.github/workflows/release.yml?raw';

import androidSettings from '../../android/settings.gradle.kts?raw';
import androidRootBuild from '../../android/build.gradle.kts?raw';
import androidGradleProps from '../../android/gradle.properties?raw';
import androidAppBuild from '../../android/app/build.gradle.kts?raw';
import androidProguard from '../../android/app/proguard-rules.pro?raw';
import androidManifest from '../../android/app/src/main/AndroidManifest.xml?raw';
import androidStrings from '../../android/app/src/main/res/values/strings.xml?raw';
import androidColors from '../../android/app/src/main/res/values/colors.xml?raw';
import androidIconBg from '../../android/app/src/main/res/drawable/ic_launcher_background.xml?raw';
import androidIconFg from '../../android/app/src/main/res/drawable/ic_launcher_foreground.xml?raw';
import androidIconAny from '../../android/app/src/main/res/mipmap-anydpi-v26/ic_launcher.xml?raw';
import androidIconRound from '../../android/app/src/main/res/mipmap-anydpi-v26/ic_launcher_round.xml?raw';
import androidSrLogo from '../../android/app/src/main/res/drawable/ic_sr_logo.xml?raw';
import androidNavHome from '../../android/app/src/main/res/drawable/ic_nav_home.xml?raw';
import androidNavRecord from '../../android/app/src/main/res/drawable/ic_nav_record.xml?raw';
import androidNavVideos from '../../android/app/src/main/res/drawable/ic_nav_videos.xml?raw';
import androidNavTools from '../../android/app/src/main/res/drawable/ic_nav_tools.xml?raw';
import androidNavSettings from '../../android/app/src/main/res/drawable/ic_nav_settings.xml?raw';
import androidIcVideocam from '../../android/app/src/main/res/drawable/ic_videocam.xml?raw';
import androidIcCamera from '../../android/app/src/main/res/drawable/ic_camera.xml?raw';
import androidIcSun from '../../android/app/src/main/res/drawable/ic_sun.xml?raw';
import androidIcMoon from '../../android/app/src/main/res/drawable/ic_moon.xml?raw';
import androidIcStorage from '../../android/app/src/main/res/drawable/ic_storage.xml?raw';
import androidIcMic from '../../android/app/src/main/res/drawable/ic_mic.xml?raw';
import androidIcPause from '../../android/app/src/main/res/drawable/ic_pause.xml?raw';
import androidIcPlay from '../../android/app/src/main/res/drawable/ic_play.xml?raw';
import androidIcStop from '../../android/app/src/main/res/drawable/ic_stop.xml?raw';
import androidIcShare from '../../android/app/src/main/res/drawable/ic_share.xml?raw';
import androidIcDelete from '../../android/app/src/main/res/drawable/ic_delete.xml?raw';
import androidIcDraw from '../../android/app/src/main/res/drawable/ic_draw.xml?raw';
import androidIcList from '../../android/app/src/main/res/drawable/ic_list.xml?raw';
import androidIcClose from '../../android/app/src/main/res/drawable/ic_close.xml?raw';
import androidMainActivity from '../../android/app/src/main/java/com/mosaddaq/srmaster/MainActivity.kt?raw';
import androidRecordService from '../../android/app/src/main/java/com/mosaddaq/srmaster/capture/ScreenRecordService.kt?raw';
import androidAnnotationOverlay from '../../android/app/src/main/java/com/mosaddaq/srmaster/overlay/AnnotationOverlayView.kt?raw';
import androidFloatingOverlay from '../../android/app/src/main/java/com/mosaddaq/srmaster/overlay/FloatingOverlayService.kt?raw';
import androidUnitTest from '../../android/app/src/test/java/com/mosaddaq/srmaster/SRMasterDefaultsTest.kt?raw';

import windowsSln from '../../windows/SRMaster.sln?raw';
import windowsCsproj from '../../windows/SRMaster/SRMaster.csproj?raw';
import windowsAppXaml from '../../windows/SRMaster/App.xaml?raw';
import windowsAppCs from '../../windows/SRMaster/App.xaml.cs?raw';
import windowsMainXaml from '../../windows/SRMaster/MainWindow.xaml?raw';
import windowsMainCs from '../../windows/SRMaster/MainWindow.xaml.cs?raw';
import windowsEngineCs from '../../windows/SRMaster/Capture/GraphicsCaptureEngine.cs?raw';
import windowsNativeMethodsCs from '../../windows/SRMaster/Overlay/NativeMethods.cs?raw';
import windowsAnnotationOverlayCs from '../../windows/SRMaster/Overlay/AnnotationOverlayWindow.cs?raw';
import windowsFloatingControlCs from '../../windows/SRMaster/Overlay/FloatingControlWindow.cs?raw';
import windowsRegionSelectorCs from '../../windows/SRMaster/Overlay/RegionSelectorWindow.cs?raw';
import windowsInstallerIss from '../../windows/installer.iss?raw';

import sharedSchema from '../../shared/Models/recording-schema.json?raw';
import sharedTokens from '../../shared/Configuration/design-tokens.json?raw';

const README_CONTENT = `# SR Master — Downloadable APK & EXE Builds

**Developer:** Mosaddaq  
**Version:** 1.0.0  
**Targets:** Android (APK), Windows 10/11 x64 (Setup EXE + Portable EXE), Web Studio  

## How to Get Downloadable APK & EXE Files via GitHub Actions

1. Push this repository to GitHub (branch \`main\`).
2. Open the **Actions** tab in your GitHub repository.
3. Choose any workflow and click **Run workflow**:
   - **Release APK & EXE (SR Master)** — builds **both** the Android APK and Windows EXEs, then attaches them to a permanent **GitHub Release** page with one-click download links.
   - **Android APK Build (SR Master)** — builds \`SR-Master-v1.0.0-android-debug.apk\` (or signed \`release\` APK) and uploads it as an Actions artifact.
   - **Windows EXE Build (SR Master)** — builds both \`SRMaster-Setup-1.0.0.exe\` (Inno Setup installer) and \`SRMaster-Portable-1.0.0.exe\` (standalone single-file EXE).
4. Alternatively, push a tag like \`git tag v1.0.0 && git push origin v1.0.0\` to trigger the full release build automatically.

## Optional Android Release Signing Secrets
For a Play-Store / release-signed APK, add these repository secrets under **Settings → Secrets and variables → Actions**:
- \`ANDROID_KEYSTORE_BASE64\` — Base64-encoded \`.keystore\` / \`.jks\` file
- \`KEYSTORE_PASSWORD\`
- \`KEY_ALIAS\`
- \`KEY_PASSWORD\`
`;

export const NATIVE_BLUEPRINT_FILES: BlueprintFile[] = [
  {
    path: 'README.md',
    platform: 'docs',
    language: 'markdown',
    description: 'Step-by-step instructions to generate and download Android APK and Windows EXE builds via GitHub Actions.',
    content: README_CONTENT,
  },
  {
    path: '.github/workflows/release.yml',
    platform: 'github',
    language: 'yaml',
    description: 'All-in-one release workflow building downloadable Android APK + Windows Setup EXE + Portable EXE and publishing a GitHub Release.',
    content: releaseYml,
  },
  {
    path: '.github/workflows/android-build.yml',
    platform: 'github',
    language: 'yaml',
    description: 'GitHub Actions workflow using Gradle 8.9 & SDK 35 to test, build, optionally sign, checksum, and upload SR-Master APK.',
    content: androidBuildYml,
  },
  {
    path: '.github/workflows/windows-build.yml',
    platform: 'github',
    language: 'yaml',
    description: 'GitHub Actions workflow on windows-latest producing both SRMaster-Setup EXE installer and standalone Portable EXE.',
    content: windowsBuildYml,
  },
  {
    path: 'android/settings.gradle.kts',
    platform: 'android',
    language: 'kotlin',
    description: 'Root Gradle settings linking the SR Master Android app module.',
    content: androidSettings,
  },
  {
    path: 'android/build.gradle.kts',
    platform: 'android',
    language: 'kotlin',
    description: 'Top-level Gradle plugin versions for Android and Kotlin.',
    content: androidRootBuild,
  },
  {
    path: 'android/gradle.properties',
    platform: 'android',
    language: 'properties',
    description: 'Gradle properties enabling AndroidX and CI memory settings.',
    content: androidGradleProps,
  },
  {
    path: 'android/app/build.gradle.kts',
    platform: 'android',
    language: 'kotlin',
    description: 'Android application Gradle config supporting debug and optionally signed release APKs.',
    content: androidAppBuild,
  },
  {
    path: 'android/app/proguard-rules.pro',
    platform: 'android',
    language: 'proguard',
    description: 'R8 / ProGuard keep rules required for release APK shrinking.',
    content: androidProguard,
  },
  {
    path: 'android/app/src/main/AndroidManifest.xml',
    platform: 'android',
    language: 'xml',
    description: 'Android manifest declaring MediaProjection, microphone, camera, and notification permissions.',
    content: androidManifest,
  },
  {
    path: 'android/app/src/main/res/values/strings.xml',
    platform: 'android',
    language: 'xml',
    description: 'Android string resources for SR Master.',
    content: androidStrings,
  },
  {
    path: 'android/app/src/main/res/values/colors.xml',
    platform: 'android',
    language: 'xml',
    description: 'Android color palette matching SR Master design tokens.',
    content: androidColors,
  },
  {
    path: 'android/app/src/main/res/drawable/ic_launcher_background.xml',
    platform: 'android',
    language: 'xml',
    description: 'Android adaptive icon background vector.',
    content: androidIconBg,
  },
  {
    path: 'android/app/src/main/res/drawable/ic_launcher_foreground.xml',
    platform: 'android',
    language: 'xml',
    description: 'Android adaptive icon foreground vector.',
    content: androidIconFg,
  },
  {
    path: 'android/app/src/main/res/mipmap-anydpi-v26/ic_launcher.xml',
    platform: 'android',
    language: 'xml',
    description: 'Android adaptive launcher icon definition.',
    content: androidIconAny,
  },
  {
    path: 'android/app/src/main/res/mipmap-anydpi-v26/ic_launcher_round.xml',
    platform: 'android',
    language: 'xml',
    description: 'Android round adaptive launcher icon definition.',
    content: androidIconRound,
  },
  { path: 'android/app/src/main/res/drawable/ic_sr_logo.xml', platform: 'android', language: 'xml', description: 'SR Master Studio circular emblem.', content: androidSrLogo },
  { path: 'android/app/src/main/res/drawable/ic_nav_home.xml', platform: 'android', language: 'xml', description: 'Bottom navigation Home icon.', content: androidNavHome },
  { path: 'android/app/src/main/res/drawable/ic_nav_record.xml', platform: 'android', language: 'xml', description: 'Bottom navigation Record icon.', content: androidNavRecord },
  { path: 'android/app/src/main/res/drawable/ic_nav_videos.xml', platform: 'android', language: 'xml', description: 'Bottom navigation Videos icon.', content: androidNavVideos },
  { path: 'android/app/src/main/res/drawable/ic_nav_tools.xml', platform: 'android', language: 'xml', description: 'Bottom navigation Tools icon.', content: androidNavTools },
  { path: 'android/app/src/main/res/drawable/ic_nav_settings.xml', platform: 'android', language: 'xml', description: 'Bottom navigation Settings icon.', content: androidNavSettings },
  { path: 'android/app/src/main/res/drawable/ic_videocam.xml', platform: 'android', language: 'xml', description: 'Quick Record icon.', content: androidIcVideocam },
  { path: 'android/app/src/main/res/drawable/ic_camera.xml', platform: 'android', language: 'xml', description: 'Screenshot camera icon.', content: androidIcCamera },
  { path: 'android/app/src/main/res/drawable/ic_sun.xml', platform: 'android', language: 'xml', description: 'Light theme toggle icon.', content: androidIcSun },
  { path: 'android/app/src/main/res/drawable/ic_moon.xml', platform: 'android', language: 'xml', description: 'Dark theme toggle icon.', content: androidIcMoon },
  { path: 'android/app/src/main/res/drawable/ic_storage.xml', platform: 'android', language: 'xml', description: 'Storage icon.', content: androidIcStorage },
  { path: 'android/app/src/main/res/drawable/ic_mic.xml', platform: 'android', language: 'xml', description: 'Microphone icon.', content: androidIcMic },
  { path: 'android/app/src/main/res/drawable/ic_pause.xml', platform: 'android', language: 'xml', description: 'Pause icon.', content: androidIcPause },
  { path: 'android/app/src/main/res/drawable/ic_play.xml', platform: 'android', language: 'xml', description: 'Play icon.', content: androidIcPlay },
  { path: 'android/app/src/main/res/drawable/ic_stop.xml', platform: 'android', language: 'xml', description: 'Stop icon.', content: androidIcStop },
  { path: 'android/app/src/main/res/drawable/ic_share.xml', platform: 'android', language: 'xml', description: 'Share icon.', content: androidIcShare },
  { path: 'android/app/src/main/res/drawable/ic_delete.xml', platform: 'android', language: 'xml', description: 'Delete icon.', content: androidIcDelete },
  { path: 'android/app/src/main/res/drawable/ic_draw.xml', platform: 'android', language: 'xml', description: 'Pen/drawing icon for floating marking tools.', content: androidIcDraw },
  { path: 'android/app/src/main/res/drawable/ic_list.xml', platform: 'android', language: 'xml', description: 'Simple list icon for the Videos library action.', content: androidIcList },
  { path: 'android/app/src/main/res/drawable/ic_close.xml', platform: 'android', language: 'xml', description: 'Close icon for floating toolbar and popup menu.', content: androidIcClose },
  {
    path: 'android/app/src/main/java/com/mosaddaq/srmaster/MainActivity.kt',
    platform: 'android',
    language: 'kotlin',
    description: 'Simple zero-scroll dark Android activity with 4 toggle cards, big red REC button, footer strip, and Videos/Settings dialogs.',
    content: androidMainActivity,
  },
  {
    path: 'android/app/src/main/java/com/mosaddaq/srmaster/capture/ScreenRecordService.kt',
    platform: 'android',
    language: 'kotlin',
    description: 'Foreground service running MediaProjection with live timer, screenshot capture, and floating control sync.',
    content: androidRecordService,
  },
  {
    path: 'android/app/src/main/java/com/mosaddaq/srmaster/overlay/AnnotationOverlayView.kt',
    platform: 'android',
    language: 'kotlin',
    description: 'Full-screen transparent marking Canvas supporting Pen, Highlight, Rect, Circle, Arrow, Line, numbered Step badges, Blackboard mode, and Eraser.',
    content: androidAnnotationOverlay,
  },
  {
    path: 'android/app/src/main/java/com/mosaddaq/srmaster/overlay/FloatingOverlayService.kt',
    platform: 'android',
    language: 'kotlin',
    description: 'Draggable floating record button with Pause/Resume/Stop/Tools/Hide menu and right-edge vertical drawing toolbar.',
    content: androidFloatingOverlay,
  },
  {
    path: 'android/app/src/test/java/com/mosaddaq/srmaster/SRMasterDefaultsTest.kt',
    platform: 'android',
    language: 'kotlin',
    description: 'JUnit smoke test executed by the GitHub Actions Android build pipeline.',
    content: androidUnitTest,
  },
  {
    path: 'windows/SRMaster.sln',
    platform: 'windows',
    language: 'sln',
    description: 'Visual Studio 2022 solution file for SR Master Windows desktop app.',
    content: windowsSln,
  },
  {
    path: 'windows/SRMaster/SRMaster.csproj',
    platform: 'windows',
    language: 'xml',
    description: '.NET 8 WPF x64 project file producing SRMaster.exe.',
    content: windowsCsproj,
  },
  {
    path: 'windows/SRMaster/App.xaml',
    platform: 'windows',
    language: 'xml',
    description: 'WPF application entry point launching MainWindow.',
    content: windowsAppXaml,
  },
  {
    path: 'windows/SRMaster/App.xaml.cs',
    platform: 'windows',
    language: 'csharp',
    description: 'WPF App code-behind.',
    content: windowsAppCs,
  },
  {
    path: 'windows/SRMaster/MainWindow.xaml',
    platform: 'windows',
    language: 'xml',
    description: 'SR Master Studio desktop UI matching web studio with Dark/Light themes, custom rounded buttons, and 8-section navigation.',
    content: windowsMainXaml,
  },
  {
    path: 'windows/SRMaster/MainWindow.xaml.cs',
    platform: 'windows',
    language: 'csharp',
    description: 'WPF code-behind wiring GraphicsCaptureEngine, PNG screenshots, WAV audio mode, media library, settings persistence, and floating controls.',
    content: windowsMainCs,
  },
  {
    path: 'windows/SRMaster/Capture/GraphicsCaptureEngine.cs',
    platform: 'windows',
    language: 'csharp',
    description: 'Windows AVI/MJPG screen capture, cursor rendering, PNG screenshot, and NAudio WASAPI loopback + microphone WAV engine.',
    content: windowsEngineCs,
  },
  {
    path: 'windows/SRMaster/Overlay/NativeMethods.cs',
    platform: 'windows',
    language: 'csharp',
    description: 'Win32 P/Invoke helpers for WDA_EXCLUDEFROMCAPTURE exclusion, click-through overlay, tool window flags, and cursor capture.',
    content: windowsNativeMethodsCs,
  },
  {
    path: 'windows/SRMaster/Overlay/AnnotationOverlayWindow.cs',
    platform: 'windows',
    language: 'csharp',
    description: 'Full-screen transparent live marking canvas (Pen, Highlight, Arrow, Box, Circle, Triangle, Eraser) captured in video.',
    content: windowsAnnotationOverlayCs,
  },
  {
    path: 'windows/SRMaster/Overlay/FloatingControlWindow.cs',
    platform: 'windows',
    language: 'csharp',
    description: 'Vertical right-edge drawing toolbar and draggable red floating bubble excluded from capture via WDA_EXCLUDEFROMCAPTURE.',
    content: windowsFloatingControlCs,
  },
  {
    path: 'windows/SRMaster/Overlay/RegionSelectorWindow.cs',
    platform: 'windows',
    language: 'csharp',
    description: 'Full-screen translucent drag-to-select recording region overlay with DPI-scaled pixel bounds.',
    content: windowsRegionSelectorCs,
  },
  {
    path: 'windows/installer.iss',
    platform: 'windows',
    language: 'ini',
    description: 'Inno Setup 6 script building SRMaster-Setup-1.0.0.exe with dynamic CI version parameter.',
    content: windowsInstallerIss,
  },
  {
    path: 'shared/Models/recording-schema.json',
    platform: 'shared',
    language: 'json',
    description: 'Shared JSON metadata schema used across Web, Android, and Windows libraries.',
    content: sharedSchema,
  },
  {
    path: 'shared/Configuration/design-tokens.json',
    platform: 'shared',
    language: 'json',
    description: 'Shared SR Master color palette and tokens.',
    content: sharedTokens,
  },
];
