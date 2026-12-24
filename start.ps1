#requires -Version 7.2
[CmdletBinding()]
param(
    [ValidateRange(1, 65535)][int]$Port = 5190,
    [switch]$SkipBuild
)
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    $app = Join-Path $PSScriptRoot 'data/server/DuChat.Server.dll'
    $client = Join-Path $PSScriptRoot 'data/web/wwwroot'
    if (!$SkipBuild) {
        dotnet publish src/DuChat.Client -f net11.0-browserwasm -c Release -o data/web
        if ($LASTEXITCODE) { throw 'Web build failed' }
        dotnet publish src/DuChat.Server -c Release -o data/server
        if ($LASTEXITCODE) { throw 'Server build failed' }
    }
    if (!(Test-Path $app) -or !(Test-Path "$client/index.html")) {
        throw 'Build the project first by running start.ps1 without -SkipBuild.'
    }

    $data = [IO.Directory]::CreateDirectory((Join-Path $PSScriptRoot 'data')).FullName
    $process = [Diagnostics.ProcessStartInfo]::new('dotnet')
    $process.WorkingDirectory = $PSScriptRoot
    $process.UseShellExecute = $false
    $process.ArgumentList.Add($app)
    $settings = $process.Environment
    $settings['Chat__Url'] = "http://127.0.0.1:$Port"
    $settings['Chat__Client'] = $client
    $settings['Chat__Keys'] = Join-Path $data 'keys'
    if (!$env:Chat__FFmpeg) {
        $binary = Get-ChildItem -LiteralPath (Join-Path $data 'ffmpeg-runtime/imageio_ffmpeg/binaries') -Filter 'ffmpeg*.exe' -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($binary) { $settings['Chat__FFmpeg'] = $binary.FullName }
    }
    $settings['ChatDatabase__Provider'] = 'Sqlite'
    $settings['ConnectionStrings__Chat'] = 'Data Source="' + (Join-Path $data 'chat.db') + '"'
    $settings['Chat__Invite'] = if ($env:Chat__Invite) { $env:Chat__Invite } else {
        [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(24))
    }
    Write-Host "DuChat  http://127.0.0.1:$Port/chat"
    Write-Host "Registration invite  $($settings['Chat__Invite'])"
    $server = [Diagnostics.Process]::Start($process)
    try {
        while (!$server.WaitForExit(500)) {}
        if ($server.ExitCode) { throw "DuChat exited with code $($server.ExitCode)" }
    } finally {
        if (!$server.HasExited) { $server.Kill() }
        $server.Dispose()
    }
} finally {
    Pop-Location
}
