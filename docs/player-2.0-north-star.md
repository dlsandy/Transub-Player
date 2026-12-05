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

## 复用边界（维护纪律）

- **单源：** 协议字段、分窗/覆盖策略、预览产物布局（`PreviewLayout`）、译目标代码（`TranslateTargetCodes`）只改 `TransubPlayer.Core`。
- **Windows：** `PreviewPaths` / `TranslateTargets` 仅为 facade；业务规则不回迁到 WPF Services。
- **Mac：** 优先消费 Engine 事件里的 `path`；磁盘哈希回退必须与 Core 一致，禁止另起命名规则。
- **壳层可双份：** UI / mpv / 打包脚本；不要为「代码复用」硬上 Avalonia/Electron。
- **ASR/MT：** 分窗（`VodAsrSessionCursor`）、SRT（`SrtWriter` / `PreviewArtifactFlusher`）、frontier、编号 MT HTTP（`OpenAiNumberedMtClient`）、CoT 剥离（`MtReasoningStripper`）、WAV 窗 polish（`WavWindowTimingPolish`）已进 Core。Win 保留富提示词 / TenVAD / UI；Engine 宿主只保留 Whisper 工厂与抽音频。

## 明确不做

成片工厂、刮削库、账号云同步、Electron、双端 Avalonia、浅色/跟随系统主题、默认包塞 CUDA/Torch。

## 契约文档

- [player-engine-protocol.md](player-engine-protocol.md)
- [ui-2.0-visual-language.md](ui-2.0-visual-language.md)
- [transub-handoff-contract.md](transub-handoff-contract.md)
