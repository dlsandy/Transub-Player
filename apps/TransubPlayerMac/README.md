# Transub Player for Mac (2.0)

**Apple Silicon only** (`arm64`). Intel Mac / Rosetta are not supported.

## Architecture

- **SwiftUI shell** — playback surface (libmpv / NSView), chrome, settings (dark cinema).
- **`TransubPlayer.Engine`** — .NET headless sidecar (`osx-arm64`), speaks [player-engine-protocol](../../docs/player-engine-protocol.md).
- Shared contracts: preview SRT layout, model manifest, handoff JSON (Transub Mac later).

## MVP

1. Open local file → play via libmpv  
2. Engine produces source (and optional MT) subtitles  
3. Keys `1` / `2` / `3` for translation / source / dual  
4. Quit kills engine process tree and releases GPU  

Deferred: LUT, enhance, seek thumbs, tray, full LAN, release-only page resolve, Transub handoff.

## Layout

```
apps/TransubPlayerMac/
  Package.swift          # SwiftPM scaffold
  Sources/TransubPlayerMac/
    TransubPlayerMacApp.swift
    EngineClient.swift   # NDJSON client
    ContentView.swift
  dev-run.sh             # one-shot: publish Engine + swift build + run
  DEV.md                 # local debug loop (Win daily / Mac verify)
  README.md
```

## Local debug

On Apple Silicon, from repo root:

```bash
bash apps/TransubPlayerMac/dev-run.sh
# optional: --skip-engine | --self-test | --release
```

Details: [DEV.md](DEV.md).

## Build notes

- Xcode 15+ / macOS 14+ recommended on Apple Silicon.
- Bundle `TransubPlayer.Engine` published as `osx-arm64` next to the app under `Contents/MacOS/` or `Contents/Resources/engine/`.
- Notarized `.dmg` / `.app` via `tools/pack-release-mac.sh` (to be added with CI macos-arm64 runner).

## Visual language

Same dark-cinema tokens as Windows — see [ui-2.0-visual-language.md](../../docs/ui-2.0-visual-language.md).
