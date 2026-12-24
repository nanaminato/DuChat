#requires -Version 5.1
[CmdletBinding()]
param(
    [ValidateSet('Start','Stop','Status','Invite','Enable','Disable','Configure')]
    [string]$Action = 'Start',
    [string]$Address,
    [switch]$Renew
)
$ErrorActionPreference = 'Stop'
# A launcher inherited from PowerShell 7 can otherwise load incompatible Windows modules.
if ($PSVersionTable.PSEdition -eq 'Desktop') {
    $env:PSModulePath = "$PSHOME\Modules;$env:SystemRoot\System32\WindowsPowerShell\v1.0\Modules"
}
$root = Split-Path -Parent $PSScriptRoot
$data = Join-Path $root 'data'
$app = Join-Path $data 'server\DuChat.Server.exe'
$client = Join-Path $data 'web\wwwroot'
$homeDir = Join-Path $env:LOCALAPPDATA 'DuChat\Server'
$configPath = Join-Path $homeDir 'server.json'
$link = Join-Path ([Environment]::GetFolderPath('Startup')) 'DuChat Server.lnk'
$local = 'http://127.0.0.1:5190'

function Get-DuChatHost {
    Get-Process -Name 'DuChat.Server' -ErrorAction SilentlyContinue |
        Where-Object { $_.Path -eq $app }
}

function Show-DuChatLan($config) {
    $port = ([uri]$config.url).Port
    $prefix = $config.subnet -replace '0/24$',''
    Write-Output "Allowed subnet: $($config.subnet)"
    $addresses = @(Get-NetIPAddress -AddressFamily IPv4 -AddressState Preferred -ErrorAction SilentlyContinue |
        Where-Object { $_.IPAddress.StartsWith($prefix) -and !$_.SkipAsSource })
    foreach ($ip in $addresses) { Write-Output "LAN: https://$($ip.IPAddress):$port" }
    if (!$addresses.Count) { Write-Warning 'Waiting for an IPv4 address on the configured LAN.' }
    $cert = Get-Item -LiteralPath "Cert:\CurrentUser\My\$($config.thumbprint)"
    $sha = [Security.Cryptography.SHA256]::Create()
    try { $fingerprint = [BitConverter]::ToString($sha.ComputeHash($cert.RawData)).Replace('-', '') }
    finally { $sha.Dispose() }
    Write-Output "SHA-256: $fingerprint"
    Write-Output "Expires: $($cert.NotAfter.ToString('yyyy-MM-dd'))"
}

if ($Action -eq 'Configure') {
    if ((Test-Path -LiteralPath $configPath) -and !$Renew) {
        throw 'A LAN profile already exists. Use -Renew only when reissuing the certificate and rebuilding clients.'
    }
    if ($Address -notmatch '^(10\.|192\.168\.|172\.(1[6-9]|2[0-9]|3[01])\.)' -or
        ([ipaddress]$Address).ToString() -ne $Address -or $Address -match '\.(0|255)$') {
        throw 'Specify the local private IPv4 address on a trusted /24 LAN.'
    }
    $nic = @(Get-NetIPAddress -AddressFamily IPv4 -IPAddress $Address |
        Where-Object { $_.PrefixLength -eq 24 -and $_.AddressState -eq 'Preferred' })
    if ($nic.Count -ne 1) { throw 'Expected a single active /24 interface for this IP.' }
    if (Test-Path -LiteralPath $configPath) {
        $encrypted = (Get-Content -LiteralPath $configPath -Raw | ConvertFrom-Json).invite
        $null = ConvertTo-SecureString -String $encrypted
    } else {
        $bytes = New-Object byte[] 24
        $rng = [Security.Cryptography.RandomNumberGenerator]::Create()
        try { $rng.GetBytes($bytes) } finally { $rng.Dispose() }
        $code = [BitConverter]::ToString($bytes).Replace('-', '')
        $encrypted = ConvertFrom-SecureString (ConvertTo-SecureString $code -AsPlainText -Force)
    }
    $null = New-Item -ItemType Directory -Path $homeDir -Force
    $options = @{
        Type = 'SSLServerAuthentication'
        Subject = "CN=DuChat LAN $Address"
        FriendlyName = "DuChat LAN $Address"
        TextExtension = @("2.5.29.17={text}IPAddress=$Address")
        KeyAlgorithm = 'RSA'
        KeyLength = 3072
        KeyExportPolicy = 'NonExportable'
        HashAlgorithm = 'SHA256'
        CertStoreLocation = 'Cert:\CurrentUser\My'
        NotAfter = (Get-Date).AddYears(3)
    }
    $cert = New-SelfSignedCertificate @options
    $sha = [Security.Cryptography.SHA256]::Create()
    try { $hash = [BitConverter]::ToString($sha.ComputeHash($cert.RawData)).Replace('-', '') }
    finally { $sha.Dispose() }
    $url = 'https://' + $Address + ':5191'
    $subnet = $Address -replace '\.\d+$','.0/24'
    @{url=$url;subnet=$subnet;thumbprint=$cert.Thumbprint;invite=$encrypted} |
        ConvertTo-Json | Set-Content -LiteralPath $configPath -Encoding ascii
    @{url=$url;sha256=$hash} | ConvertTo-Json | Set-Content -LiteralPath "$homeDir\client.json" -Encoding ascii
    $pem = [Convert]::ToBase64String($cert.RawData, 'InsertLineBreaks')
    @('-----BEGIN CERTIFICATE-----',$pem,'-----END CERTIFICATE-----') |
        Set-Content -LiteralPath "$homeDir\DuChat-LAN.pem" -Encoding ascii
    Write-Output "LAN profile configured for $subnet. Use the current IP on each device."
    return
}

if ($Action -eq 'Disable') {
    if (Test-Path -LiteralPath $link) {
        $shortcut = (New-Object -ComObject WScript.Shell).CreateShortcut($link)
        if (!$shortcut.Arguments.Contains($PSCommandPath)) { throw 'Unrelated startup entry' }
        Remove-Item -LiteralPath $link
    }
    return
}
if ($Action -eq 'Status') {
    $processes = @(Get-DuChatHost)
    Write-Output "Start at login: $(Test-Path -LiteralPath $link)"
    if (!$processes.Count) { Write-Output 'DuChat Server stopped'; return }
    Get-NetTCPConnection -State Listen | Where-Object { $_.OwningProcess -in $processes.Id } |
        Select-Object LocalAddress,LocalPort,OwningProcess | Format-Table | Out-Host
    Show-DuChatLan (Get-Content -LiteralPath $configPath -Raw | ConvertFrom-Json)
    return
}
if ($Action -eq 'Stop') {
    foreach ($proc in Get-DuChatHost) {
        $proc.Kill()
        if (!$proc.WaitForExit(8000)) { throw 'Could not stop DuChat Server' }
    }
    return
}
if (!(Test-Path -LiteralPath $configPath)) { throw 'Configure the per-user DuChat LAN profile first.' }
$profileData = Get-Content -LiteralPath $configPath -Raw | ConvertFrom-Json
$secret = ConvertTo-SecureString -String $profileData.invite
$credentials = New-Object System.Net.NetworkCredential -ArgumentList 'DuChat',$secret
if ($Action -eq 'Invite') {
    $credentials.Password
    return
}
if (!(Test-Path -LiteralPath $app) -or !(Test-Path -LiteralPath "$client\index.html")) { throw 'Publish the server and web client first.' }
if ($Action -eq 'Enable') {
    $shortcut = (New-Object -ComObject WScript.Shell).CreateShortcut($link)
    if ((Test-Path -LiteralPath $link) -and !$shortcut.Arguments.Contains($PSCommandPath)) { throw 'Unrelated startup entry' }
    $shortcut.TargetPath = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
    $shortcut.Arguments = '-NoProfile -NonInteractive -WindowStyle Hidden -File "' + $PSCommandPath + '" -Action Start'
    $shortcut.WorkingDirectory = $root
    $shortcut.Description = 'Start DuChat Server for this Windows user'
    $shortcut.WindowStyle = 7
    $shortcut.Save()
    return
}

# Keep a second launch from initializing another instance on the same SQLite file.
$guard = [IO.File]::Open("$homeDir\launch.lock",'OpenOrCreate','ReadWrite','None')
try {
    if (Get-DuChatHost) { Write-Output 'DuChat Server already running'; return }
    if (Get-NetTCPConnection -LocalPort 5190 -State Listen -ErrorAction SilentlyContinue) { throw 'Port 5190 is in use.' }
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $app
    $psi.WorkingDirectory = $root
    $psi.CreateNoWindow = $true
    $psi.UseShellExecute = $false
    $vars = $psi.EnvironmentVariables
    $vars['Chat__Url'] = $local
    $vars['Chat__Client'] = $client
    $vars['Chat__Keys'] = Join-Path $data 'keys'
    if (!$env:Chat__FFmpeg) {
        $binary = Get-ChildItem -LiteralPath (Join-Path $data 'ffmpeg-runtime/imageio_ffmpeg/binaries') -Filter 'ffmpeg*.exe' -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($binary) { $vars['Chat__FFmpeg'] = $binary.FullName }
    }
    $vars['Chat__Invite'] = $credentials.Password
    $vars['ChatDatabase__Provider'] = 'Sqlite'
    $vars['ConnectionStrings__Chat'] = 'Data Source="' + (Join-Path $data 'chat.db') + '"'
    $vars['Logging__LogLevel__Default'] = 'Warning'
    # Bind before DHCP is ready. Kestrel checks both addresses for each accepted connection.
    $vars['Chat__Lan__Url'] = 'https://0.0.0.0:' + ([uri]$profileData.url).Port
    $vars['Chat__Lan__Subnet'] = $profileData.subnet
    $vars['Chat__Lan__Thumbprint'] = $profileData.thumbprint
    $child = [Diagnostics.Process]::Start($psi)
    if ($child.WaitForExit(2000)) { throw "DuChat exited with code $($child.ExitCode)" }
    Write-Output "$local/chat"
    Show-DuChatLan $profileData
} finally {
    $guard.Dispose()
}
