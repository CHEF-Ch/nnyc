# nnyc

nnyc is an independent Android tablet remote desktop and game streaming project based on Moonlight Android. It uses Sunshine as its streaming host and retains the upstream GPL-3.0 license.

## 0.1.1 preview

The Windows companion checks the local Sunshine listener and displays a QR code or a copyable connection URI. It prefers a usable IPv4 address from a physical network with a gateway when available. IPv6 and VPN addresses remain available in the selector. It uses the existing Sunshine service and needs the .NET 8 Desktop Runtime on Windows x64.

In the Android app, choose the add-host button, scan the QR code or paste the connection URI, and confirm the address. Select the host and complete the standard Sunshine PIN flow. The QR and URI contain an address and port. They carry no PIN, account credentials or host identity secret.

For a paired online host, **Open desktop** starts a matching Desktop session directly. Tap the host itself for other apps. If a different app is running, the desktop shortcut leaves it running. You can explicitly switch from the app list. During a stream, drag or tap the **⋯** button for keyboard, shortcuts, performance stats and finger input. Finger input offers a touchpad, an absolute mouse pointer and native multitouch when the host advertises support. In native touch mode, use the menu to open the keyboard. Per-host quality presets become active at the next connection.

The preview still needs an already reachable route to Sunshine and a firewall rule allowing the client address. Automatic source-address admission, integrated Windows installation, privacy display, and full end-to-end tablet testing are future work.

### Build the preview

Build and sign a test APK with the Gradle Wrapper and the Android SDK packages specified in the project. On Windows, build the companion with the .NET 8 SDK.

```powershell
.\gradlew.bat :app:assembleNonRootDebug
dotnet publish windows/NnycHost/NnycHost.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:DebugType=None -p:DebugSymbols=false
```

Run the regression checks on Windows with Java 17 and .NET 8.

```powershell
.\tests\run-regressions.ps1
```

## Upstream Moonlight Android


[![AppVeyor Build Status](https://ci.appveyor.com/api/projects/status/232a8tadrrn8jv0k/branch/master?svg=true)](https://ci.appveyor.com/project/cgutman/moonlight-android/branch/master)
[![Translation Status](https://hosted.weblate.org/widgets/moonlight/-/moonlight-android/svg-badge.svg)](https://hosted.weblate.org/projects/moonlight/moonlight-android/)

[Moonlight for Android](https://moonlight-stream.org) is an open source client for NVIDIA GameStream and [Sunshine](https://github.com/LizardByte/Sunshine).

Moonlight for Android will allow you to stream your full collection of games from your Windows PC to your Android device,
whether in your own home or over the internet.

Moonlight also has a [PC client](https://github.com/moonlight-stream/moonlight-qt) and [iOS/tvOS client](https://github.com/moonlight-stream/moonlight-ios).

You can follow development on our [Discord server](https://moonlight-stream.org/discord) and help translate Moonlight into your language on [Weblate](https://hosted.weblate.org/projects/moonlight/moonlight-android/).

## Downloads
* [Google Play Store](https://play.google.com/store/apps/details?id=com.limelight)
* [Amazon App Store](https://www.amazon.com/gp/product/B00JK4MFN2)
* [F-Droid](https://f-droid.org/packages/com.limelight)
* [APK](https://github.com/moonlight-stream/moonlight-android/releases)

## Building
* Install Android Studio and the Android NDK
* Run ‘git submodule update --init --recursive’ from within moonlight-android/
* In moonlight-android/, create a file called ‘local.properties’. Add an ‘ndk.dir=’ property to the local.properties file and set it equal to your NDK directory.
* Build the APK using Android Studio or gradle

## Authors

* [Cameron Gutman](https://github.com/cgutman)  
* [Diego Waxemberg](https://github.com/dwaxemberg)  
* [Aaron Neyer](https://github.com/Aaronneyer)  
* [Andrew Hennessy](https://github.com/yetanothername)

Moonlight is the work of students at [Case Western](http://case.edu) and was
started as a project at [MHacks](http://mhacks.org).
