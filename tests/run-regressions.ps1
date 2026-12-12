param([string]$GradleExecutable, [switch]$Offline, [string]$EasyTierNativeDir)

$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
if (-not $GradleExecutable) {
    $GradleExecutable = Join-Path $repo 'AndroidDev/gradle-9.7.1/bin/gradle.bat'
    if (-not (Test-Path -LiteralPath $GradleExecutable)) {
        $GradleExecutable = Join-Path $repo 'gradlew.bat'
    }
}
$bundledSdk = Join-Path $repo 'AndroidDev/sdk'
$originalAndroidHome = $env:ANDROID_HOME
if (-not $env:ANDROID_HOME -and -not $env:ANDROID_SDK_ROOT -and (Test-Path -LiteralPath $bundledSdk)) {
    $env:ANDROID_HOME = $bundledSdk
}
$javaBin = if ($env:JAVA_HOME) { Join-Path $env:JAVA_HOME 'bin' }
$javac = if ($javaBin) { Join-Path $javaBin 'javac.exe' } else { 'javac' }
$java = if ($javaBin) { Join-Path $javaBin 'java.exe' } else { 'java' }
$classes = Join-Path ([IO.Path]::GetTempPath()) ('nnyc-regression-' + [guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $classes
Push-Location -LiteralPath $repo
try {
    $gradleArgs = @('--console=plain', ':app:assembleNonRootDebug')
    if ($EasyTierNativeDir) {
        $nativeDir = (Get-Item -LiteralPath $EasyTierNativeDir).FullName
        $gradleArgs += @("-PnnycEasyTierNativeDir=$nativeDir", ':app:assembleNonRootDebugAndroidTest')
    }
    if ($Offline) { $gradleArgs += '--offline' }
    & $GradleExecutable @gradleArgs
    if ($LASTEXITCODE) { throw 'Android APK build failed' }
    $src = 'app/src/main/java/com/limelight'
    $files = @(
        "$src/computers/RouteSelector.java"
        'tests/desktop/RouteSelectorTest.java'
        "$src/NativeTouchContacts.java"
        "$src/SessionPanelLayout.java"
        'tests/desktop/SessionPanelLayoutTest.java'
        "$src/nvstream/SessionLaunchAction.java"
        "$src/nvstream/input/MouseButtonPacket.java"
        'tests/touch/NativeTouchContactsTest.java'
        'tests/desktop/SessionLaunchActionTest.java'
        "$src/preferences/VideoQualityFallback.java"
        'tests/desktop/VideoQualityFallbackTest.java'
        "$src/devicetools/PrivacyLeaseState.java"
        'tests/desktop/PrivacyLeaseStateTest.java'
        "$src/preferences/HostCode.java"
        "$src/preferences/AssistedPairingCode.java"
        "$src/preferences/EasyTierStreamForwarding.java"
        'tests/desktop/AssistedPairingCodeTest.java'
        'tests/emulated-touch/PointerReleaseTest.java'
    )
    $files += (Get-ChildItem -LiteralPath "$src/binding/input/touch", 'tests/emulated-touch/fixtures' -Filter '*.java').FullName
    & $javac -encoding UTF-8 -d $classes @files
    if ($LASTEXITCODE) { throw 'Java test compilation failed' }
    foreach ($suite in @('com.limelight.computers.RouteSelectorTest', 'com.limelight.NativeTouchContactsTest', 'com.limelight.SessionPanelLayoutTest',
            'com.limelight.nvstream.SessionLaunchActionTest', 'com.limelight.preferences.VideoQualityFallbackTest',
            'PointerReleaseTest', 'AssistedPairingCodeTest', 'com.limelight.devicetools.PrivacyLeaseStateTest')) {
        & $java -cp $classes $suite
        if ($LASTEXITCODE) { throw "$suite failed" }
    }
    dotnet run --project tests/host/HostAddressTests.csproj
    if ($LASTEXITCODE) { throw 'Windows host address tests failed' }
    dotnet run --project tests/windows-ui/WindowsUiTests.csproj
    if ($LASTEXITCODE) { throw 'Windows UI regression checks failed' }
} finally {
    $env:ANDROID_HOME = $originalAndroidHome
    Pop-Location
    $created = Get-Item -LiteralPath $classes
    if ($created.Parent.FullName -eq [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\') -and
            $created.Name -match '^nnyc-regression-[0-9a-f]{32}$' -and
            -not ($created.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        Remove-Item -LiteralPath $created.FullName -Recurse -Force
    }
}
