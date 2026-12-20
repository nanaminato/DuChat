#requires -Version 7.2
[CmdletBinding()]
param(
    [ValidateRange(1, 65535)][int]$Port = 5190,
    [switch]$LegacyWeb,
    [switch]$SkipBuild
)
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    $web = Join-Path $PSScriptRoot 'src/DuChat.Web'
    $app = Join-Path $PSScriptRoot 'data/server/DuChat.Server.dll'
    $client = if ($LegacyWeb) { Join-Path $web 'dist/duchat-web/browser' } else { Join-Path $PSScriptRoot 'data/web/wwwroot' }
    if (!$SkipBuild) {
        if ($LegacyWeb) {
            if (!(Test-Path "$web/node_modules/@angular/cli/bin/ng.js")) {
                npm --prefix $web ci --no-audit --no-fund
                if ($LASTEXITCODE) { throw 'npm ci failed' }
            }
            npm --prefix $web run build
        } else {
            dotnet publish src/DuChat.Client -f net11.0-browserwasm -c Release -o data/web
        }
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
