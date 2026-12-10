# Download Windows ffmpeg essentials into native/ffmpeg for ASR extract / clips / thumbs.
# Essentials build (~35 MB .7z) from gyan.dev — GPLv3. Optional for pack; ASR falls back to libmpv.
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$dest = Join-Path $root "native\ffmpeg"
New-Item -ItemType Directory -Force -Path (Join-Path $root "native") | Out-Null

function Get-7zr {
    $seven = Join-Path $root "native\7zr.exe"
    if (Test-Path $seven) { return $seven }
    Write-Host "Downloading 7zr.exe..."
    Invoke-WebRequest -Uri "https://www.7-zip.org/a/7zr.exe" -OutFile $seven -UseBasicParsing
    return $seven
}

$ready = Join-Path $dest "ffmpeg.exe"
if ((Test-Path $ready) -and -not $Force) {
    Write-Host "ffmpeg already present: $ready"
    exit 0
}

# Prefer GitHub mirror (often faster than gyan.dev from CN networks), then official redirect.
$urls = @(
    "https://github.com/GyanD/codexffmpeg/releases/download/9.1/ffmpeg-9.1-essentials_build.7z",
    "https://www.gyan.dev/ffmpeg/builds/ffmpeg-release-essentials.7z"
)
$archive = Join-Path $root "native\ffmpeg-release-essentials.7z"
$headers = @{ "User-Agent" = "TransubPlayer" }
$downloaded = $false
foreach ($url in $urls) {
    try {
        Write-Host "Downloading ffmpeg essentials from $url ..."
        Invoke-WebRequest -Uri $url -OutFile $archive -UseBasicParsing -Headers $headers
        if ((Test-Path $archive) -and ((Get-Item $archive).Length -gt 1MB)) {
            $downloaded = $true
            break
        }
    }
    catch {
        Write-Host "Download failed: $($_.Exception.Message)"
    }
}
if (-not $downloaded) {
    throw "Could not download ffmpeg essentials from any mirror."
}

$seven = Get-7zr
$extractRoot = Join-Path $root "native\_ffmpeg_extract"
if (Test-Path $extractRoot) { Remove-Item $extractRoot -Recurse -Force }
New-Item -ItemType Directory -Force -Path $extractRoot | Out-Null
& $seven x "-o$extractRoot" $archive | Out-Null

$exe = Get-ChildItem -Path $extractRoot -Filter ffmpeg.exe -Recurse | Select-Object -First 1
if (-not $exe) { throw "Archive extracted but ffmpeg.exe was not found." }

if (Test-Path $dest) { Remove-Item $dest -Recurse -Force }
New-Item -ItemType Directory -Force -Path $dest | Out-Null
$binDir = $exe.DirectoryName
foreach ($name in @("ffmpeg.exe", "ffprobe.exe", "ffplay.exe")) {
    $src = Join-Path $binDir $name
    if (Test-Path $src) {
        Copy-Item $src (Join-Path $dest $name) -Force
    }
}

# Keep a short license pointer (gyan builds are GPLv3).
@"
FFmpeg essentials Windows build from https://www.gyan.dev/ffmpeg/builds/
License: GPLv3 (see https://ffmpeg.org/legal.html)
Fetched for Transub Player ASR audio extract / optional clip & thumbnail tools.
"@ | Set-Content -Path (Join-Path $dest "README.txt") -Encoding UTF8

Remove-Item $archive -Force -ErrorAction SilentlyContinue
Remove-Item $extractRoot -Recurse -Force -ErrorAction SilentlyContinue

if (-not (Test-Path $ready)) { throw "ffmpeg missing at $ready" }
Write-Host "ffmpeg ready: $ready"
