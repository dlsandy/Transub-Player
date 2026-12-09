# Open-source vs release-only boundary

Transub Player’s **public** tree must stay free of adult live-cam site integration and bundled AV-domain lexicons. Official installers/portable zips are built with a private `release-only/` overlay on the maintainer machine.

## Public OSS (allowed)

- Local file playback, mpv, Whisper ASR, optional llama translation
- Generic Open URL / Favorites / stream record for **direct** HTTP(S)/HLS/rtmp
- User glossary path (`GlossaryPath` / Transub `glossary.json` reuse)
- Non-AV scene profiles (anime, drama, …)
- **General** JA ASR fixes: `Assets/ja-asr-general-fixes.json` (no adult pairs)
- **General** JA→ZH name fixes: `Assets/ja-name-zh-fixes.json` (common surname / reading → preferred Chinese; e.g. キラ→吉良)
- Generic subtitle sanitize (hallucination / prompt-leak / kinship) with **empty** name-stem tables
- Hook façades: `ReleaseFeatures`, `INetworkStreamResolver`, `ILivePlaybackBridge`, `IAvLexiconHooks`, …

## Release-only (forbidden in public git)

Path: `release-only/` (gitignored). Required for `tools/pack-release.ps1`.

| Area | Contents |
|------|----------|
| LiveCam | `LiveCam*.cs`, `SealedText.cs`, seal tooling, StripchatLiveProbe |
| Lexicon | `domain-pack.seal`, plaintext `av-*.json` / full `ja-asr-domain-fixes.json` / `mt-trained-remaps.json`, loaders |
| AV scene | SoftKeys / GalKeys (sealed literals) → `av_soft` |
| MT prompt | Adult-tone suffix for `av_soft` (sealed) |
| Name stems | Full EXTRA pollution stem tables |

See `release-only/README.md` on a maintainer checkout.

### Sealed domain pack

- Format: `TSDP` header + XOR payload (same material as `SealedText`)
- Built by `release-only/tools/build-domain-pack.ps1`
- **Never** commit `domain-pack.seal` to the public source tree; ship only inside release zips / GitHub Releases binaries
- Obfuscation against casual scans — not cryptographic secrecy

## Guardrails

1. `.gitignore` ignores `/release-only/` and known sensitive filenames if misplaced (including `domain-pack.seal`).
2. `tools/assert-oss-clean.ps1` — run before PRs; also invoked by `pack-release.ps1`.
3. `.cursor/rules/oss-compliance.mdc` — Agent rule: never add the above into the public tree.

## GitCode / history note

Deleting plaintext from the working tree is not enough if GitCode still has older commits with `av-*.json` / LiveCam sources. After the cleanup commit:

1. Push the cleaned tip and ask GitCode support to re-review (「已移除公开树中的成人词库明文，改为 release-only 密封包」).
2. If they still flag historical blobs, create a **new** GitCode repo from a history-scrubbed export, or use `git filter-repo` / fresh orphan branch **only on the GitCode remote** (keep GitHub history if desired).

## Maintainer setup

```powershell
# Overlay must already exist (private backup). Then refresh lexicons + seal:
powershell -ExecutionPolicy Bypass -File release-only\tools\sync-preview-lexicon.ps1
powershell -ExecutionPolicy Bypass -File tools\bootstrap-release-only.ps1 -CheckOnly
powershell -ExecutionPolicy Bypass -File tools\pack-release.ps1
```

OSS-only `dotnet build` / `dotnet run` works **without** the overlay (live-cam page resolve and AV lexicons disabled; general JA ASR still applies).
