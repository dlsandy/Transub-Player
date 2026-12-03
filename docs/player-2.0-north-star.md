# Transub Player 2.0 — North Star

**命题：** 从「字幕随后到」升级为「跟得上你在看的那一秒」。

## 锁定战略

| 支柱 | 一句话 |
|------|--------|
| P1 延迟跃迁 | 自适应分窗 + 播放头投机识别 + ASR/MT 优先级队列 |
| P2 真直播字幕 | 滚动音频窗 Live ASR；译文可降级 |
| P3 引擎可插拔 | `IAsrEngine` / `ITranslateEngine`；默认包仍轻量 |
| P4 解巨石 + Transub | 编排拆分；成片可选自动加载 |
| P5 Win/Mac | Windows 保 WPF；Mac = SwiftUI + Engine sidecar；**仅 Apple Silicon** |
| P6 UI | **深色影院唯一主题**；字幕进度一等视觉；不做皮肤店 |

## 平台

- **Windows：** WPF 壳 + 进程内 Core
- **Mac：** SwiftUI 壳 + `TransubPlayer.Engine`（`osx-arm64` only）；不支持 Intel / 官方 Rosetta

## 明确不做

成片工厂、刮削库、账号云同步、Electron、双端 Avalonia、浅色/跟随系统主题、默认包塞 CUDA/Torch。

## 契约文档

- [player-engine-protocol.md](player-engine-protocol.md)
- [ui-2.0-visual-language.md](ui-2.0-visual-language.md)
- [transub-handoff-contract.md](transub-handoff-contract.md)
