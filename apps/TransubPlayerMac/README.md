# Transub Player for Mac (2.x)

**Apple Silicon only** (`arm64`). Intel Mac / Rosetta are not supported.

Aligned with the Windows **2.1.0** feature surface where noted below (scene tone / LUT, managed ASR/MT, setup wizard). Still an early shell — true live ASR / TenVad and seek-thumb UI remain incomplete.

## Architecture

- **SwiftUI shell** — in-process **libmpv** (OpenGL render; not external `mpv --wid`), dark-cinema chrome, playlist/favorites/settings/LAN/tray/record, setup wizard, online subtitle picker.
- **`TransubPlayer.Engine`** — .NET sidecar (`osx-arm64`): Whisper CoreML ASR + managed llama-server MT (download / install / spawn).
- Shared preview layout: `~/Library/Application Support/TransubPlayer/preview/{hash12}/`.
- Requires Homebrew `mpv` for `libmpv` (`brew install mpv`).

## Feature surface (excl. Transub handoff)

| Area | Status |
|------|--------|
| Open local / URL / drag-drop / recent / resume | Yes |
| Transport (prev/seek/play/next/stop/mute/vol/speed/FS) | Yes |
| Hotkeys (space · arrows · M · F · S · E · [ ] · , . · 1/2/3) | Yes |
| Context menu on video | Yes |
| Subtitle source Off / Online / Local / Live | Yes (bar + menu + Settings; Online = SubtitleCat/Xunlei picker) |
| Whisper ASR → preview SRT | Yes (Live source; download turbo in Settings) |
| MT via managed llama-server | Yes (local only; auto-download Metal runtime + TranslateGemma) |
| Dual ASR coverage on scrubber | Yes |
| Playlist / favorites | Yes |
| Picture enhance + LUT | Yes |
| Scene tone + extended color grade | Yes (ffmpeg sample; hold Y to compare) |
| LAN share / tray / record / screenshot | Yes |
| Seek thumbs hover popup | Partial (API present; UI later) |
| Live ASR / TenVad | Not yet |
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
First MT: Settings → **安装翻译运行时** (or open a video with translation on) — Engine downloads llama-server (Metal) + TranslateGemma (~2.5GB) into `~/Library/Application Support/TransubPlayer/advanced-llm` and auto-spawns on port 39281 (same as Windows managed MT).

Details: [DEV.md](DEV.md).
