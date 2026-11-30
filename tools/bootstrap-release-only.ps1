# Ensure release-only/ overlay exists for local release builds.
# Does not fetch secrets from the network — only verifies/creates the folder scaffold.
param(
    [switch]$CheckOnly
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$ro = Join-Path $root 'release-only'
$props = Join-Path $ro 'TransubPlayer.Release.props'

function Test-Overlay {
    if (-not (Test-Path $props)) { return $false }
    $need = @(
        'LiveCam\LiveCamStreamResolver.cs',
        'LiveCam\ReleaseLiveCamModule.cs',
        'Lexicon\ReleaseLexiconModule.cs',
        'Lexicon\DomainPackStore.cs',
        'Lexicon\Assets\domain-pack.seal'
    )
    foreach ($rel in $need) {
        if (-not (Test-Path (Join-Path $ro $rel))) { return $false }
    }
    return $true
}

if (Test-Overlay) {
    Write-Host "release-only overlay OK: $ro"
    exit 0
}

if ($CheckOnly) {
    Write-Error "release-only overlay missing or incomplete. See docs/oss-boundary.md"
    exit 1
}

Write-Host @"
release-only/ is missing or incomplete.

Restore it from your private backup / maintainer machine, then optionally:
  powershell -ExecutionPolicy Bypass -File release-only\tools\sync-preview-lexicon.ps1

Public OSS clones intentionally omit this folder. Official packs require it.
"@
exit 1
