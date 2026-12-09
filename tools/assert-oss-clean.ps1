# Fail if sensitive release-only content has leaked into the public OSS tree.
# Excludes release-only/, this script's own allowlist comments, and docs/oss-boundary.md.
param(
    [string]$Root = ""
)

$ErrorActionPreference = 'Stop'
if (-not $Root) { $Root = Split-Path -Parent $PSScriptRoot }
Set-Location $Root

$failures = [System.Collections.Generic.List[string]]::new()

function Add-Fail([string]$msg) { $failures.Add($msg) | Out-Null }

function Test-ExcludedPath([string]$full) {
    $norm = $full.Replace('/', '\')
    if ($norm -match '\\release-only(\\|$|\.)') { return $true }
    if ($norm -match '\\tools\\assert-oss-clean\.ps1$') { return $true }
    if ($norm -match '\\docs\\oss-boundary\.md$') { return $true }
    if ($norm -match '\\.cursor\\rules\\oss-compliance\.mdc$') { return $true }
    if ($norm -match '\\bin\\' -or $norm -match '\\obj\\' -or $norm -match '\\artifacts\\') { return $true }
    if ($norm -match '\\\.build-check' -or $norm -match '\\data\\') { return $true }
    if ($norm -match '\\.git\\') { return $true }
    return $false
}

# Forbidden filenames under the public tree
$forbiddenNames = @(
    'LiveCamStreamResolver.cs', 'LiveCamSeal.cs', 'LiveCamCdn.cs', 'LiveCamHlsPlaylist.cs',
    'LiveCamHlsProxy.cs', 'LiveCamMouflonDecoder.cs', 'LiveCamMouflonKeys.cs',
    'LiveCamRoomStatus.cs', 'LiveCamConnect.cs', 'SealedText.cs',
    'AvGlossaryLexicon.cs', 'JaAsrDomainLexicon.cs', 'MtTrainedRemapLexicon.cs',
    'av-domain-glossary.json', 'av-actor-glossary.json',
    'ja-asr-domain-fixes.json', 'ja-asr-adult-fixes.json', 'mt-trained-remaps.json',
    'domain-pack.seal',
    '_seal_stripchat.py'
)

Get-ChildItem -Path $Root -Recurse -File -ErrorAction SilentlyContinue |
    Where-Object { -not (Test-ExcludedPath $_.FullName) } |
    ForEach-Object {
        if ($forbiddenNames -contains $_.Name) {
            Add-Fail "Forbidden file in OSS tree: $($_.FullName.Substring($Root.Length).TrimStart('\'))"
        }
    }

if (Test-Path (Join-Path $Root 'tools\StripchatLiveProbe')) {
    Add-Fail 'tools\StripchatLiveProbe must not exist in OSS (belongs in release-only/tools/)'
}

# Content scans (source + docs, not binaries)
$scanGlobs = @('*.cs', '*.xaml', '*.ps1', '*.md', '*.py', '*.json', '*.csproj', '*.props', '*.mdc')
$brandRe = [regex]'stripchat\.com|StripchatLiveProbe|_seal_stripchat|LiveCamSeal\.|class LiveCam'
$softKeyRe = [regex]'(?i)("fc2"|fc2).{0,200}(ssis-|softkeys)'
$adultPromptRe = [regex]'保留成人语气、拟声与语气词'
# Public general JA ASR table must stay non-adult (full pairs live in release-only / domain-pack.seal).
$publicAdultLexRe = [regex]'おちんちん|ちんちん|チンチン'

foreach ($pat in $scanGlobs) {
    Get-ChildItem -Path $Root -Recurse -File -Filter $pat -ErrorAction SilentlyContinue |
        Where-Object { -not (Test-ExcludedPath $_.FullName) } |
        ForEach-Object {
            $rel = $_.FullName.Substring($Root.Length).TrimStart('\')
            try { $text = Get-Content -LiteralPath $_.FullName -Raw -ErrorAction Stop } catch { return }
            if ($null -eq $text) { return }

            if ($brandRe.IsMatch($text)) {
                Add-Fail "Sensitive live-cam / brand marker in $rel"
            }
            if ($softKeyRe.IsMatch($text)) {
                Add-Fail "AV SoftKeys-style content in $rel"
            }
            if ($adultPromptRe.IsMatch($text)) {
                Add-Fail "Adult MT prompt text in $rel"
            }
            if ($rel -match '(?i)Assets\\ja-asr-general-fixes\.json$' -and $publicAdultLexRe.IsMatch($text)) {
                Add-Fail "Adult JA ASR pairs leaked into public general lexicon: $rel"
            }
        }
}

if ($failures.Count -gt 0) {
    Write-Host 'assert-oss-clean FAILED:' -ForegroundColor Red
    $failures | ForEach-Object { Write-Host "  - $_" -ForegroundColor Red }
    exit 1
}

Write-Host 'assert-oss-clean: OK (no release-only leakage in public tree)'
exit 0
