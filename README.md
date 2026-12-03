# nnyc

nnyc is an independent Android tablet remote desktop and game streaming project based on Moonlight Android. It uses Sunshine on Windows and includes a desktop controller based on Moonlight Qt. Android is a controller. The Android fork retains the upstream GPL-3.0 license.

## Windows integrated setup

Run `nnyc-setup-win-x64.exe`. The Windows home offers **控制其他电脑** and **允许控制本机**. The controller includes the [Moonlight Qt 6.2.0 Windows release and corresponding source](https://github.com/moonlight-stream/moonlight-qt/releases/tag/v6.2.0). Pair or open Desktop by address, or launch its native device and game library. The installer also contains the [signed Sunshine 2026.914.233613 installer and corresponding source](https://github.com/LizardByte/Sunshine/releases/tag/v2026.914.233613) and the .NET Desktop runtime. A controller-only installation can enable the host role later. Installing a new Sunshine service requires administrator consent. Existing service settings and pairings are preserved. Upgrades suggest the previous helper directory. New installations default to the current user's Programs folder.

On a new installation, the setup generates a local admin login and puts it in the current user's Windows Credential Manager. Existing Sunshine accounts can opt into the same store from the assistant login window. Use **清除已保存登录** to remove only the local stored login. The optional first-install firewall rules allow Sunshine streaming from the local subnet on Windows Private networks. Windows Public profiles and routed campus networks use their existing narrow rules.

To build the integrated setup with an official Windows x64 MSI of the pinned version, run:

```powershell
.\windows\Build-Installer.ps1 -SunshineMsi <path-to-msi> -MoonlightPortable <path-to-official-x64-zip> -OutputDirectory <release-directory>
```

## Windows and Android pairing

The Windows companion checks the local Sunshine listener and displays a QR code or a copyable connection URI. It prefers a usable IPv4 address from a physical network with a gateway when available. IPv6 and VPN addresses remain available in the selector. The framework-dependent standalone build uses the .NET 8 Desktop Runtime. The integrated installer includes its own runtime.

For Android, open **允许控制本机 → 开始扫码配对**. Scan the two-minute invitation on Android or paste it into Add device. Approve the matching request in the Windows window. Android checks the host certificate against the invitation. Existing Sunshine accounts may need one local sign-in, with optional storage in Windows Credential Manager. For ordinary PC or Android PIN pairing, use **输入控制端 PIN** in the host window, select the matching device and enter the four digits shown on the controller. Both flows submit approval through the certificate-pinned local management API. The address-only QR does not carry pairing credentials.

During a device change, disconnect the old controller while keeping the host app open, then resume from the separately paired controller. Exclusive live input handoff between two controllers still requires host-side arbitration.

If the Sunshine service protects its credential directory, export only the Sunshine public `cacert.pem` with administrator access to `%LOCALAPPDATA%/nnyc/sunshine-public-cert.pem` for the Windows user running the helper. The assistant checks this certificate against the service before sending management credentials.

For a paired online host, **Open desktop** starts a matching Desktop session directly. Tap the host itself for other apps. If a different app is running, the desktop shortcut leaves it running. You can explicitly switch from the app list. On Android, the device home fits phone and tablet widths, and settings are grouped into video and audio, input, app and host, and advanced options. During a stream, drag **⋯** or tap it to open the side panel for input, shortcuts, quality, performance stats and reconnect. Finger input offers a touchpad, an absolute mouse pointer and native multitouch when the host advertises support. In native touch mode, use the menu to open the keyboard. Per-host quality presets become active at the next connection.

The preview needs a reachable route to Sunshine and a firewall rule allowing the client address. See the [host feature notes](windows/HOST-FEATURES.md) for the opt-in Android file transfer and privacy-screen preview.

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
