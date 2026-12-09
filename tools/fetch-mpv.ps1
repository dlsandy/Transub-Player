# Download Windows libmpv (mpv-dev) into native/mpv for Transub Player.
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$dest = Join-Path $root "native\mpv"
New-Item -ItemType Directory -Force -Path (Join-Path $root "native") | Out-Null

function Get-7zr {
    $seven = Join-Path $root "native\7zr.exe"
    if (Test-Path $seven) { return $seven }
    Write-Host "Downloading 7zr.exe..."
    Invoke-WebRequest -Uri "https://www.7-zip.org/a/7zr.exe" -OutFile $seven -UseBasicParsing
    return $seven
}

Write-Host "Looking up latest mpv-dev (libmpv) win64 build..."
$headers = @{ "User-Agent" = "TransubPlayer" }
$rel = Invoke-RestMethod -Uri "https://api.github.com/repos/zhongfly/mpv-winbuild/releases/latest" -Headers $headers
# Prefer plain x86_64 (no AVX2 hard requirement). Skip LGPL-only / debug packages.
$asset = $rel.assets |
    Where-Object { $_.name -match '^mpv-dev-x86_64-.*\.7z$' } |
    Where-Object { $_.name -notmatch 'lgpl|debug|v3' } |
    Select-Object -First 1
if (-not $asset) {
    $asset = $rel.assets |
        Where-Object { $_.name -match '^mpv-dev-x86_64-.*\.7z$' } |
        Where-Object { $_.name -notmatch 'lgpl|debug' } |
        Select-Object -First 1
}
if (-not $asset) {
    throw "No mpv-dev-x86_64 *.7z asset found on zhongfly/mpv-winbuild latest release."
}

$archive = Join-Path $root "native\$($asset.name)"
Write-Host "Downloading $($asset.name)..."
Invoke-WebRequest -Uri $asset.browser_download_url -OutFile $archive -UseBasicParsing

$seven = Get-7zr
if (Test-Path $dest) { Remove-Item $dest -Recurse -Force }
New-Item -ItemType Directory -Force -Path $dest | Out-Null
& $seven x "-o$dest" $archive | Out-Null

$dll = Get-ChildItem -Path $dest -Filter libmpv-2.dll -Recurse | Select-Object -First 1
if (-not $dll) { throw "Archive extracted but libmpv-2.dll was not found." }

# Flatten so native/mpv/libmpv-2.dll is at the root (headers stay under include/ if present).
if ($dll.DirectoryName -ne $dest) {
    $srcRoot = $dll.DirectoryName
    Get-ChildItem $srcRoot | ForEach-Object {
        Move-Item $_.FullName (Join-Path $dest $_.Name) -Force
    }
    # Drop empty nesting left behind.
    Get-ChildItem $dest -Directory | Where-Object {
        -not (Get-ChildItem $_.FullName -Recurse -File -ErrorAction SilentlyContinue)
    } | Remove-Item -Recurse -Force -ErrorAction SilentlyContinue
}

# Keep runtime DLL (+ fonts.conf if shipped). Drop MinGW import libs from the install tree copy later;
# headers under include/ are useful for local reference and are gitignored with native/.
Get-ChildItem $dest -Filter "*.a" -Recurse -ErrorAction SilentlyContinue | Remove-Item -Force
Get-ChildItem $dest -Filter "*.def" -Recurse -ErrorAction SilentlyContinue | Remove-Item -Force

Remove-Item $archive -Force -ErrorAction SilentlyContinue
$ready = Join-Path $dest "libmpv-2.dll"
if (-not (Test-Path $ready)) { throw "Flatten failed; libmpv-2.dll missing at $ready" }
Write-Host "libmpv ready: $ready"
