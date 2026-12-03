# Download TEN VAD Windows x64 prebuilt into native/ten-vad (used by Transub Player).
# Source: https://github.com/TEN-framework/ten-vad (Apache-2.0 + Agora additional terms)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$dest = Join-Path $root "native\ten-vad"
New-Item -ItemType Directory -Force -Path $dest | Out-Null

$dllUrl = "https://github.com/TEN-framework/ten-vad/raw/main/lib/Windows/x64/ten_vad.dll"
$licenseUrl = "https://raw.githubusercontent.com/TEN-framework/ten-vad/main/LICENSE"
$dllPath = Join-Path $dest "ten_vad.dll"
$licensePath = Join-Path $dest "LICENSE.txt"

function Get-RemoteFile([string]$Url, [string]$OutFile) {
    $candidates = @(
        $Url,
        ("https://ghfast.top/" + $Url),
        ("https://mirror.ghproxy.com/" + $Url)
    )
    $last = $null
    foreach ($u in $candidates) {
        Write-Host "Downloading $u ..."
        & curl.exe -L --fail --retry 2 --retry-delay 2 --connect-timeout 20 -o $OutFile $u
        if ($LASTEXITCODE -eq 0 -and (Test-Path $OutFile) -and ((Get-Item $OutFile).Length -gt 0)) {
            return
        }
        $last = $LASTEXITCODE
    }
    throw "Download failed (last exit=$last): $Url"
}

Get-RemoteFile -Url $dllUrl -OutFile $dllPath
Get-RemoteFile -Url $licenseUrl -OutFile $licensePath

$info = Get-Item $dllPath
if ($info.Length -lt 100000) {
    throw "ten_vad.dll looks too small ($($info.Length) bytes) — download may be an HTML error page."
}

Write-Host "TEN VAD ready: $dllPath ($([math]::Round($info.Length / 1KB)) KB)"
Write-Host "License: $licensePath"
