# Transub Player

<p>
  <a href="https://github.com/dlsandy/Transub-Player/releases"><img src="https://img.shields.io/github/v/release/dlsandy/Transub-Player?display_name=tag&logo=github" alt="Release"></a>
  <a href="https://github.com/dlsandy/Transub-Player/releases"><img src="https://img.shields.io/github/downloads/dlsandy/Transub-Player/total?logo=github" alt="Downloads"></a>
  <a href="https://github.com/dlsandy/Transub-Player/stargazers"><img src="https://img.shields.io/github/stars/dlsandy/Transub-Player" alt="Stars"></a>
  <img src="https://img.shields.io/badge/RTX%20VSR-%E8%B6%85%E5%88%86-76B900?logo=nvidia&logoColor=white" alt="NVIDIA RTX Video Super Resolution">
  <a href="https://github.com/dlsandy/Transub-Player"><img src="https://img.shields.io/badge/platform-Windows%2010%2F11-0078D6?logo=windows&logoColor=white" alt="Windows"></a>
  <img src="https://img.shields.io/badge/macOS-Apple%20Silicon-000000?logo=apple&logoColor=white" alt="macOS Apple Silicon">
  <a href="https://dotnet.microsoft.com/"><img src="https://img.shields.io/badge/.NET-10.0-512BD4?logo=dotnet&logoColor=white" alt=".NET"></a>
</p>

<p>
  <img src="https://img.shields.io/badge/Live%20MT-8%20targets-ff6b35" alt="Live translation targets">
  <img src="https://img.shields.io/badge/%E7%AE%80%E4%B8%AD-CHS-DE2910" alt="Simplified Chinese">
  <img src="https://img.shields.io/badge/%E7%B9%81%E4%B8%AD-CHT-DE2910" alt="Traditional Chinese">
  <img src="https://img.shields.io/badge/%E6%97%A5%E6%9C%AC%E8%AA%9E-JA-BC002D" alt="Japanese">
  <img src="https://img.shields.io/badge/%ED%95%9C%EA%B5%AD%EC%96%B4-KO-003478" alt="Korean">
  <img src="https://img.shields.io/badge/English-EN-00247D" alt="English">
  <img src="https://img.shields.io/badge/Espa%C3%B1ol-ES-AA151B" alt="Spanish">
  <img src="https://img.shields.io/badge/Portugu%C3%AAs-PT--BR-009C3B" alt="Portuguese (Brazil)">
  <img src="https://img.shields.io/badge/%D0%A0%D1%83%D1%81%D1%81%D0%BA%D0%B8%D0%B9-RU-D52B1E" alt="Russian">
</p>

[English](README.md) | [简体中文](README.zh-CN.md) | [日本語](README.ja.md) | [한국어](README.ko.md) | Español

**Not just understand it — make it look better.**

Live subtitle translation that keeps up with the second you’re watching; scene tone and LUTs that lift the picture.  
Foreign films, dramas, anime — watch first, even without a subtitle file. Open a video and the picture appears right away; readable subtitles catch up soon after.

<p align="center">
  <img src="docs/images/cover.jpg" alt="Transub Player — live dual subtitles while watching" width="900">
</p>

> Transub Player subtitle player · **2.x** (current [2.1.0](CHANGELOG.md)) · Windows · macOS Apple Silicon (early)  

> Download the Windows installer or portable zip from [GitHub](https://github.com/dlsandy/Transub-Player/releases) or [GitCode](https://gitcode.com/AndyDai/TransubPlayer/releases). You can also use **Check for updates** inside the app. Mac: see [`apps/TransubPlayerMac/README.md`](apps/TransubPlayerMac/README.md).

---

## What’s new in 2.x

| Capability | What you notice |
| --- | --- |
| **Latency leap** | Adaptive windows + playhead-first ASR/MT so readable subtitles catch the second you’re watching |
| **Live subtitle translation** | Targets: Simplified / Traditional Chinese, JA, KO, EN, ES, PT-BR, RU; translation · source · dual in one tap; source still plays if MT isn’t ready |
| **Scene tone** | Auto grade from the current frame (optional follow-while-playing); remembered preferences & intensity; or manual sliders + 3D LUTs |
| **Picture enhance** | `E` cycles Off / Light / Enhance (sharpen, deband, HQ scale); stacks with scene tone |
| **True live ASR** | Rolling recognition for live / open streams / screen capture (can disable); optional TEN VAD skips near-silence |
| **In-process libmpv** | Windows D3D11 render in-process — no more `mpv.exe` + IPC; quit clean |
| **macOS Apple Silicon** | Early SwiftUI + Engine sidecar: scene tone / LUT, managed ASR/MT downloads, setup wizard (not Intel / Rosetta) |

---

## Why Transub Player

**Live subtitles while you watch**  
Built-in Whisper generates as you play. Progress stays visible — you can tell it’s working, not hanging. If they lag far behind, recognition can restart from the playhead (or use **Restart from here**).

**Translation · Source · Dual — one click**  
Casual viewing? Switch to translation. Learning? Switch to dual. If translation isn’t ready yet, source subtitles still play — watching never stops. Shortcuts `1` / `2` / `3`.

**Translation targets & UI languages**  
Change source and translation target while playing — Simplified / Traditional Chinese, Japanese, Korean, English, Spanish, Portuguese (Brazil), Russian. UI packs cover the same set (简体 / 繁體 / EN / ES / PT-BR / JA / KO / RU). The file name can help guess the source language; **Auto** source can confirm or correct weak guesses via multi-window probing. Defaults aim for “understand quickly,” with room to upgrade later.

**Scene tone · LUT · enhance**  
Right-click → Color grade: scene tone (estimate from the picture, optional follow) + brightness / contrast / saturation sliders + built-in or custom 3D LUTs (`.cube` / `.3dl` / `.hald`). Picture enhance stacks with tone; turn enhance down if playback stutters.

**Streams play — and record**  
Open common network stream URLs directly. Want to rewatch later? Record to local storage in one step. VOD streams with a known duration get a scrubbable seek bar.

**Scan to play on your phone**  
Control-bar Wi‑Fi entry plus shared folders; pick files in the phone browser. Live subtitles still come from desktop Whisper / translation — switch translation / source / dual / off on the page. Minimize to tray so LAN and recognition keep running.

**Deep match with Transub**  
Generate high-quality release subtitles with [Transub](https://www.transub.cc); when they’re ready, the player can prompt you to play them. Full cleanup / QC stays in Transub — Player is not a subtitle factory.

---

## Who it’s for

- You want to understand foreign media now — without hunting subtitle sites  
- You don’t have ready-made subtitles, and don’t want a heavy workflow just to watch one episode  
- You want subtitles that keep up *and* a picture that feels better (scene tone / LUT / enhance)  
- You care more about “can I keep watching?” than “is this release-ready subtitle?”

For publish-ready Chinese subtitles, full cleanup, and QC, use the companion product [Transub](https://www.transub.cc).

---

## Download & start

1. Get a release from [GitHub Releases](https://github.com/dlsandy/Transub-Player/releases) or [GitCode Releases](https://gitcode.com/AndyDai/TransubPlayer/releases) (or use **Check for updates** in the app):
   - **Installer** (recommended): `TransubPlayer-*-win-x64-setup.exe` — next, next, done
   - **Portable**: `TransubPlayer-*-win-x64.zip` — unzip and run `TransubPlayer.exe`
2. If SmartScreen says Windows protected your PC, choose **More info** → **Run anyway**
3. Finish the first-run setup wizard (you can associate common video formats)
4. Open or drop a video; if recognition / translation models aren’t installed yet, follow the prompts — then live subtitles start

> If a subtitle file already sits next to the video, it loads first; you can switch back to live subtitles anytime.  
> Installed builds store settings and models under `%LocalAppData%\Transub Player\data\`; portable builds use `data\` next to the exe.

### Three steps

1. Open or drop a local video (or open a stream URL)
2. Wait for subtitles, then watch along; open **Color grade** when you want a better look
3. Switch as needed: translation / source / dual (`1` / `2` / `3`)

---

## Shortcuts


| Action | Keys |
| --- | --- |
| Open | Ctrl+O |
| Play / Pause | Space · click video |
| Seek back / forward | ← / → |
| Translation / Source / Dual | 1 / 2 / 3 |
| Delay / advance subtitles | Z / X |
| Show / hide subtitles | V |
| Picture enhance (Off / Light / Enhance) | E |
| Playlist | L |
| Next / Previous | N / P |
| Fullscreen | F · F11 · Enter · double-click |
| Screenshot | S |
| Mute | M |
| Exit fullscreen | Esc |


More options live in the context menu and Settings (UI language, file associations, subtitle look, model install, scene-tone preference, and more).

---

## How it works


| Layer | Tech |
| --- | --- |
| Shell | Windows: WPF · macOS: SwiftUI (Apple Silicon) |
| Video | In-process libmpv (Windows D3D11 · Mac OpenGL) |
| Speech recognition | Built-in Whisper (whisper.cpp / GGML turbo, download on demand; Mac via Engine sidecar) |
| Translation | llama-server + Hy-MT / TranslateGemma GGUF (on demand; Engine-managed on Mac) |
| Shared core | `TransubPlayer.Core` + headless Engine (windows, coverage, SRT, numbered MT…) |


Main path: **open a local video → readable subtitles ASAP → translation can fall back → tone is optional → quit clean.**

---

## Build from source

Requires Windows + .NET SDK. First run needs network access to fetch libmpv and models.

```powershell
powershell -ExecutionPolicy Bypass -File tools\fetch-mpv.ps1
powershell -ExecutionPolicy Bypass -File tools\fetch-ten-vad.ps1
dotnet run --project src\TransubPlayer\TransubPlayer.csproj
```

The public tree intentionally omits some release-only modules (site-specific live resolve and bundled AV-domain lexicons). See [docs/oss-boundary.md](docs/oss-boundary.md). Official packs are built with a private `release-only/` overlay on maintainer machines.

Pack a release (Player + libmpv + embedded Whisper; model weights not included). Output goes to `artifacts\pack\` (setup + portable zip; [Inno Setup 6](https://jrsoftware.org/isinfo.php) is required to build the setup):

```powershell
powershell -ExecutionPolicy Bypass -File tools\pack-release.ps1
# Portable or setup only:
# powershell -ExecutionPolicy Bypass -File tools\pack-release.ps1 -Target Portable
# powershell -ExecutionPolicy Bypass -File tools\pack-release.ps1 -Target Setup
```

First recognition: Settings → Models → download whisper turbo.

---

## System requirements

- Windows 10 / 11 (64-bit); macOS Apple Silicon (early shell — see Mac README)
- Internet required the first time to download recognition / translation models (offline playback afterward for prepared content)
- Optional GPU acceleration (auto or manual; with multiple GPUs, pick the recognition GPU under Settings → Advanced); works without a discrete GPU

---

## Tips

- Subtitles appear **slightly behind** the picture — normal for live generation; if they lag far behind, recognition can restart from the playhead
- Goal is “understandable and followable,” not release-grade subtitles
- Without a translation model, source subtitles still work
- Scene tone is off by default; turn it on in the Color grade panel (optional **Enable on open**); preference / intensity can be remembered per title
- On quit, processes started by the player exit together — nothing left running in the background

---

## Support the project

Transub Player is a free local player. If it helps you, you can support ongoing maintenance:

- **[Sponsor on Afdian](https://afdian.com/order/create?user_id=67555ba68b0411f1839e5254001e7c00&remark=&affiliate_code=)** (voluntary) — same link as **Support the project…** in the app menu
- [Star](https://github.com/dlsandy/Transub-Player) the repo, open Issues / PRs, or share it with someone who needs it

Sponsorship is voluntary: skipping it does not limit any features, and sponsoring unlocks nothing extra. It is separate from [Transub](https://www.transub.cc) Pro.

---

## Changelog

See [CHANGELOG.md](CHANGELOG.md) (English) · [CHANGELOG.zh-CN.md](CHANGELOG.zh-CN.md) · [CHANGELOG.ja.md](CHANGELOG.ja.md) · [CHANGELOG.ko.md](CHANGELOG.ko.md)

Product north star: [docs/player-2.0-north-star.md](docs/player-2.0-north-star.md)

---

## In one line

> Not just understand it — make it look better. Subtitles keep up; scene tone lifts the frame.
