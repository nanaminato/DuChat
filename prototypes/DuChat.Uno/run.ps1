#requires -Version 7.2
param([switch]$SkipBuild, [switch]$NoServer)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
Push-Location $PSScriptRoot
try {
    $out = Join-Path $PSScriptRoot '../../data/uno-proof/site-final'
    if (!$SkipBuild) {
        dotnet build ../../src/DuChat.Server -c Debug
        dotnet build DuChat.Probe -f net11.0-desktop -c Release
        dotnet build DuChat.Probe -f net11.0-android -c Debug -p:RuntimeIdentifiers=android-x64 -p:EmbedAssembliesIntoApk=true -p:AndroidSdkDirectory=$env:ANDROID_HOME -p:JavaSdkDirectory=$env:JAVA_HOME
        dotnet publish DuChat.Probe -f net11.0-browserwasm -c Release -p:PublishTrimmed=true -o $out
        python preload.py
    }
    if (!$NoServer) { python -u demo.py }
} finally {
    Pop-Location
}
