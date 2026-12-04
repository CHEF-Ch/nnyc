param(
    [Parameter(Mandatory=$true)] [string]$SunshineMsi,
    [Parameter(Mandatory=$true)] [string]$MoonlightPortable,
    [Parameter(Mandatory=$true)] [string]$OutputDirectory,
    [string]$EasyTierSetup,
    [string]$EasyTierCoreZip,
    [string]$CampusFirewallPreset
)
$ErrorActionPreference = 'Stop'
$msi = (Get-Item -LiteralPath $SunshineMsi).FullName
$expected = '1D7FED8BEECD5889DC7FF14CF9F42D6D38F37C3066C13C6C2A5F4E91847E0CCF'
if ((Get-FileHash -Algorithm SHA256 -LiteralPath $msi).Hash -ne $expected) {
    throw 'Unexpected Sunshine MSI version or hash.'
}
if ((Get-AuthenticodeSignature -LiteralPath $msi).Status -ne 'Valid') {
    throw 'The official Sunshine MSI signature could not be verified.'
}
$moonlight = (Get-Item -LiteralPath $MoonlightPortable).FullName
if ((Get-FileHash -Algorithm SHA256 -LiteralPath $moonlight).Hash -ne '6F91D268B41ED5CA8066D9D7578DC403B8DB190991FF48F00B1700465F8F7EBF') {
    throw 'Unexpected Moonlight portable archive.'
}
$packageName = 'nnyc-setup-win-x64.exe'
$output = [IO.Path]::GetFullPath($OutputDirectory)
$null = New-Item -ItemType Directory -Path $output -Force
$staging = Join-Path ([IO.Path]::GetTempPath()) ('nnyc-publish-' + [guid]::NewGuid().ToString('N'))
$project = Join-Path $PSScriptRoot 'NnycHost/NnycHost.csproj'
$publish = @('publish', $project, '-c', 'Release', '-r', 'win-x64', '--self-contained', 'true',
    '-p:PublishSingleFile=true', '-p:EnableCompressionInSingleFile=true',
    '-p:IncludeNativeLibrariesForSelfExtract=true', '-p:DebugType=None', "-p:SunshineInstaller=$msi", "-p:MoonlightPortable=$moonlight", '-o', $staging)
if ($EasyTierSetup) {
    $easyTierPackage = (Get-Item -LiteralPath $EasyTierSetup).FullName
    if ((Get-FileHash -Algorithm SHA256 -LiteralPath $easyTierPackage).Hash -ne '0F92D378658FE5B5B150F6DBD06C0069B7E9C10E2DC127BCAC6149F5185B5678') {
        throw 'Unexpected EasyTier 2.6.4 Windows x64 installer digest.'
    }
    $publish += "-p:EasyTierInstaller=$easyTierPackage"
}
if ($EasyTierCoreZip) {
    $easyTierCore = (Get-Item -LiteralPath $EasyTierCoreZip).FullName
    if ((Get-FileHash -Algorithm SHA256 -LiteralPath $easyTierCore).Hash -ne '27AF91E270E554709B048BD32327FEFD2DFCE5062AE1E8701AF7550C6F525F84') {
        throw 'Unexpected EasyTier 2.6.4 Windows x64 core archive digest.'
    }
    $publish += "-p:EasyTierCoreZip=$easyTierCore"
}
$starterScreensavers = Join-Path (Split-Path $PSScriptRoot -Parent) 'AndroidDev/starter-screensavers'
if (Test-Path -LiteralPath $starterScreensavers -PathType Container) {
    $publish += "-p:StarterScreensavers=$starterScreensavers"
}
if ($CampusFirewallPreset) {
    $campusPreset = (Get-Item -LiteralPath $CampusFirewallPreset).FullName
    $publish += "-p:CampusFirewallPreset=$campusPreset"
}
dotnet @publish
if ($LASTEXITCODE) { exit $LASTEXITCODE }
$stagedExe = Join-Path $staging 'nnyc-host.exe'
$check = Start-Process -FilePath $stagedExe -ArgumentList '--verify-bundle' -Wait -PassThru -WindowStyle Hidden
if ($check.ExitCode) { throw 'Bundled Sunshine verification failed.' }
if ($EasyTierSetup) {
    $easyTierCheck = Start-Process -FilePath $stagedExe -ArgumentList '--verify-easytier-bundle' -Wait -PassThru -WindowStyle Hidden
    if ($easyTierCheck.ExitCode) { throw 'Bundled EasyTier verification failed.' }
}
if ($EasyTierCoreZip) {
    $easyTierCoreCheck = Start-Process -FilePath $stagedExe -ArgumentList '--verify-easytier-core-bundle' -Wait -PassThru -WindowStyle Hidden
    if ($easyTierCoreCheck.ExitCode) { throw 'Bundled EasyTier core verification failed.' }
}
if ($CampusFirewallPreset) {
    $campusCheck = Start-Process -FilePath $stagedExe -ArgumentList '--verify-campus-bundle' -Wait -PassThru -WindowStyle Hidden
    if ($campusCheck.ExitCode) { throw 'Bundled campus firewall preset or starter screensaver verification failed.' }
}
$outputExe = Join-Path $output $packageName
if (Test-Path -LiteralPath $outputExe) { throw 'The installer output already exists.' }
Copy-Item -LiteralPath $stagedExe -Destination $outputExe
Get-FileHash -LiteralPath $outputExe -Algorithm SHA256
