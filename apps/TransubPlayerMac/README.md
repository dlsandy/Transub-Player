# Transub Player for Mac (2.0)

**Apple Silicon only** (`arm64`). Intel Mac / Rosetta are not supported.

## Architecture

- **SwiftUI shell** — in-process **libmpv** (OpenGL render; not external `mpv --wid`), dark-cinema chrome, playlist/favorites/settings/LAN/tray/record.
- **`TransubPlayer.Engine`** — .NET sidecar (`osx-arm64`): Whisper CoreML ASR + optional llama-server MT.
- Shared preview layout: `~/Library/Application Support/TransubPlayer/preview/{hash12}/`.
- Requires Homebrew `mpv` for `libmpv` (`brew install mpv`).

## Feature surface (excl. Transub handoff)

| Area | Status |
|------|--------|
| Open local / URL / drag-drop / recent / resume | Yes |
| Transport (prev/seek/play/next/stop/mute/vol/speed/FS) | Yes |
| Hotkeys (space · arrows · M · F · S · E · [ ] · , . · 1/2/3) | Yes |
| Context menu on video | Yes |
| Whisper ASR → preview SRT | Yes (download turbo in Settings) |
| MT via llama-server | Yes if server up; else degrade |
| Dual ASR coverage on scrubber | Yes |
| Playlist / favorites | Yes |
| Picture enhance + LUT | Yes |
| LAN share / tray / record / screenshot | Yes |
| Seek thumbs hover popup | Partial (API present; UI later) |
| Transub handoff | Deferred |

## Local debug

```bash
bash apps/TransubPlayerMac/dev-run.sh
# optional: --skip-engine | --self-test | --release
```

## Release pack

```bash
bash tools/pack-release-mac.sh
open dist/mac/TransubPlayer.app
```

First ASR: Settings → **Download Whisper turbo** (~1.6GB).  
MT: run llama-server on `TRANSUB_PRO_LLM_BASE_URL` (default `http://127.0.0.1:8080/v1`).

Details: [DEV.md](DEV.md).
