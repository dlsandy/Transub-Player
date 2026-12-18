# Transub Player

<p>
  <a href="https://github.com/dlsandy/Transub-Player/releases"><img src="https://img.shields.io/github/v/release/dlsandy/Transub-Player?display_name=tag&logo=github" alt="Release"></a>
  <a href="https://github.com/dlsandy/Transub-Player/releases"><img src="https://img.shields.io/github/downloads/dlsandy/Transub-Player/total?logo=github" alt="Downloads"></a>
  <a href="https://github.com/dlsandy/Transub-Player/stargazers"><img src="https://img.shields.io/github/stars/dlsandy/Transub-Player" alt="Stars"></a>
  <img src="https://img.shields.io/badge/RTX%20VSR-%E8%B6%85%E5%88%86-76B900?logo=nvidia&logoColor=white" alt="NVIDIA RTX 视频超分">
  <a href="https://github.com/dlsandy/Transub-Player"><img src="https://img.shields.io/badge/platform-Windows%2010%2F11-0078D6?logo=windows&logoColor=white" alt="Windows"></a>
  <img src="https://img.shields.io/badge/macOS-Apple%20Silicon-000000?logo=apple&logoColor=white" alt="macOS Apple Silicon">
  <a href="https://dotnet.microsoft.com/"><img src="https://img.shields.io/badge/.NET-10.0-512BD4?logo=dotnet&logoColor=white" alt=".NET"></a>
</p>

<p>
  <img src="https://img.shields.io/badge/Live%20MT-8%20targets-ff6b35" alt="八种译文目标">
  <img src="https://img.shields.io/badge/%E7%AE%80%E4%B8%AD-CHS-DE2910" alt="简体中文">
  <img src="https://img.shields.io/badge/%E7%B9%81%E4%B8%AD-CHT-DE2910" alt="繁体中文">
  <img src="https://img.shields.io/badge/%E6%97%A5%E6%9C%AC%E8%AA%9E-JA-BC002D" alt="日本語">
  <img src="https://img.shields.io/badge/%ED%95%9C%EA%B5%AD%EC%96%B4-KO-003478" alt="한국어">
  <img src="https://img.shields.io/badge/English-EN-00247D" alt="English">
  <img src="https://img.shields.io/badge/Espa%C3%B1ol-ES-AA151B" alt="Español">
  <img src="https://img.shields.io/badge/Portugu%C3%AAs-PT--BR-009C3B" alt="Português (Brasil)">
  <img src="https://img.shields.io/badge/%D0%A0%D1%83%D1%81%D1%81%D0%BA%D0%B8%D0%B9-RU-D52B1E" alt="Русский">
</p>

[English](README.md) | [简体中文](README.zh-CN.md) | [日本語](README.ja.md) | [한국어](README.ko.md)

**不只看得懂，还更好看。**

实时字幕翻译跟上你正在看的那一秒；场景影调与 LUT 让画面更有质感。  
外语片、日剧、韩剧、动漫 —— 没有字幕也能先看；打开视频，画面立刻出来，可读字幕随后跟上。

<p align="center">
  <img src="docs/images/cover.jpg" alt="Transub Player — 边看边出双语字幕" width="900">
</p>

> Transub Player字幕播放器 · **2.x**（当前 [2.1.0](CHANGELOG.zh-CN.md)）· Windows · macOS Apple Silicon（早期）  

> 从 [GitHub](https://github.com/dlsandy/Transub-Player/releases) 或 [GitCode](https://gitcode.com/AndyDai/TransubPlayer/releases) 下载 Windows 安装程序或便携包。软件内也可「检查更新」。Mac 见 [`apps/TransubPlayerMac/README.md`](apps/TransubPlayerMac/README.md)。

---

## 2.x 亮点

| 能力 | 你能感受到什么 |
| --- | --- |
| **延迟跃迁** | 自适应分窗 + 播放头优先识别 / 翻译，字幕更快跟上「正在看的那一秒」 |
| **实时字幕翻译** | 译文目标：简中 / 繁中 / 日 / 韩 / 英 / 西 / 葡（巴西）/ 俄；原文 · 译文 · 双语一键切换；译文挂了仍可看原文 |
| **场景影调** | 按当前画面自动估调，可跟随播放；偏好（自然 / 鲜明 / 电影 / 胶片…）与强度可记；也可手滑滑块 + 3D LUT |
| **画质增强** | `E` 在关 / 轻量 / 增强间循环（锐化、去色带、高质量缩放）；与影调叠加使用 |
| **真直播识别** | 直播 / 开放流 / 屏幕捕获滚动 ASR（可关）；可选 TEN VAD 跳过近乎静音窗 |
| **进程内 libmpv** | Windows 用 D3D11 进程内渲染，不再拉起 `mpv.exe`；更干净，更快速 |
| **macOS Apple Silicon** | 早期 SwiftUI + Engine sidecar：场景影调 / LUT、按需 ASR/MT 下载、设置向导（不含 Intel / Rosetta） |

---

## 为什么选它

**边看边出字幕**  
内嵌 Whisper 实时生成；进度一目了然——你知道它在工作，而不是干等。明显落后时会从播放头重新识别（也可手动「从这里识别」）。

**原文 · 译文 · 双语，一键切换**  
轻松看切译文；对照学切双语。翻译暂不可用，原文字幕照常播放，观影不中断。快捷键 `1` / `2` / `3`。

**译文目标与界面语言**  
片源语、译文语播放中随时切换——简体 / 繁体中文、日语、韩语、英语、西班牙语、葡萄牙语（巴西）、俄语。界面语言覆盖同一套（简中 / 繁中 / 英 / 西 / 葡 / 日 / 韩 / 俄）。文件名可辅助猜片源语；「自动」片源语会用多窗探测校正。默认先求尽快看懂，需要时再增强。

**影调 · LUT · 画质**  
右键「影调」：场景影调（按画面估调、可跟随）+ 亮度 / 对比度 / 饱和度等滑块 + 内置 / 自定义 3D LUT（`.cube` / `.3dl` / `.hald`）。画质增强与影调可叠加；卡顿时把增强改回关闭或轻量。

**直播也能播，还能录**  
常见网络流地址直接播放；想稍后回看，可一键录制到本地。有总时长的点播流支持进度条拖拽。

**手机扫码，局域网也能看**  
控制栏 Wi‑Fi + 共享文件夹，手机浏览器选片。实时字幕仍由电脑 Whisper / 翻译生成；网页可切译文 / 原文 / 双语 / 关。可最小化到托盘继续跑。

**深度匹配 Transub**  
用 [Transub](https://www.transub.cc) 生成高质量成片字幕后，播放器可提示加载播放。成片级清洗 / 质检仍在 Transub，不在 Player 里做工厂流水线。

---

## 适合这样的你

- 想马上看懂外语内容，又不想到处找字幕  
- 没有现成字幕，也不想为「看一集」折腾复杂工具  
- 既要字幕跟得上，也想画面更舒服一点（影调 / LUT / 增强）  
- 更在意「能不能继续看下去」，而不是「字幕能不能直接发片」

需要可直接发布的中文字幕、完整清洗与质检时，请使用配套产品 [Transub](https://www.transub.cc)。

---

## 下载与开始

1. 在 [GitHub Releases](https://github.com/dlsandy/Transub-Player/releases) 或 [GitCode Releases](https://gitcode.com/AndyDai/TransubPlayer/releases) 下载（也可用软件内「检查更新」）：
   - **安装程序**（推荐）：`TransubPlayer-*-win-x64-setup.exe`，一路下一步即可
   - **便携包**：`TransubPlayer-*-win-x64.zip`，解压后运行 `TransubPlayer.exe`
2. 若 SmartScreen 提示「已保护你的电脑」，点「更多信息」→「仍要运行」
3. 按首次配置向导完成推荐设置（可顺带关联常见视频格式）
4. 打开或拖入影片；若尚未安装识别 / 翻译模型，按提示下载后即可边看边出字幕

> 同文件夹里若已有字幕文件，会优先直接加载；需要时也可改回「边看边出」。  
> 安装版的设置与模型在 `%LocalAppData%\Transub Player\data\`；便携版在解压目录下的 `data\`。

### 三步上手

1. 打开或拖入本地影片（或打开流媒体地址）
2. 等字幕出现，跟着画面看下去；需要时打开「影调」调画面
3. 按需切换：译文 / 原文 / 双语（`1` / `2` / `3`）

---

## 常用快捷键


| 操作 | 按键 |
| --- | --- |
| 打开 | Ctrl+O |
| 播放 / 暂停 | 空格 · 单击画面 |
| 快退 / 快进 | ← / → |
| 译文 / 原文 / 双语 | 1 / 2 / 3 |
| 字幕延后 / 提前 | Z / X |
| 显示 / 隐藏字幕 | V |
| 画质增强（关 / 轻量 / 增强） | E |
| 播放列表 | L |
| 下一个 / 上一个 | N / P |
| 全屏 | F · F11 · Enter · 双击画面 |
| 截图 | S |
| 静音 | M |
| 退出全屏 | Esc |


更多选项见右键菜单与设置窗口（界面语言、文件关联、字幕外观、模型安装、场景影调偏好等）。

---

## 工作原理


| 层 | 技术 |
| --- | --- |
| 外壳 / 界面 | Windows：WPF · macOS：SwiftUI（Apple Silicon） |
| 画面渲染 | 进程内 libmpv（Windows D3D11 · Mac OpenGL） |
| 语音识别 | 内嵌 Whisper（whisper.cpp / GGML turbo，按需下载；Mac 经 Engine sidecar） |
| 翻译 | llama-server + Hy-MT / TranslateGemma GGUF（按需；Mac 由 Engine 托管） |
| 共享核心 | `TransubPlayer.Core` + 无头 Engine（分窗、覆盖、SRT、编号 MT…） |


主路径：**打开本地片 → 尽快看到可读字幕 → 译文可降级 → 影调可选 → 关掉就干净。**

---

## 从源码构建

环境要求：Windows + .NET SDK，首次需联网拉取 libmpv 与模型。

```powershell
powershell -ExecutionPolicy Bypass -File tools\fetch-mpv.ps1
powershell -ExecutionPolicy Bypass -File tools\fetch-ten-vad.ps1
dotnet run --project src\TransubPlayer\TransubPlayer.csproj
```

公开仓库故意不含部分正式版模块（站点专用直播解析、随包 AV 域词库）。边界说明见 [docs/oss-boundary.md](docs/oss-boundary.md)。官方安装包在维护者本机用私有 `release-only/` 叠加层打包。

打包发行版（Player + libmpv + 内嵌 Whisper，不含模型权重），产物输出到 `artifacts\pack\`（安装程序 + 便携 zip；需本机安装 [Inno Setup 6](https://jrsoftware.org/isinfo.php) 才会生成 setup）：

```powershell
powershell -ExecutionPolicy Bypass -File tools\pack-release.ps1
# 仅便携包 / 仅安装程序：
# powershell -ExecutionPolicy Bypass -File tools\pack-release.ps1 -Target Portable
# powershell -ExecutionPolicy Bypass -File tools\pack-release.ps1 -Target Setup
```

首次识别：设置 → 模型 → 下载 whisper turbo。

---

## 系统要求

- Windows 10 / 11（64 位）；macOS Apple Silicon（早期壳，见 Mac README）
- 首次使用需联网下载识别 / 翻译模型（之后可离线播放已准备好的内容）
- 可选 GPU 加速（自动或手动；多显卡时可在设置 → 高级指定识别用 GPU）；无独显也可用

---

## 小贴士

- 字幕会**稍晚于画面**出现，属边看边生成的正常现象；明显落后时可自动从播放头重新识别
- 目标是「能看懂、跟得上」，不是成片发布级字幕
- 没有翻译模型时，仍可先看原文字幕继续播放
- 场景影调默认关闭；在影调面板手动开启（可选「打开时启用」）；偏好 / 强度可按片记忆
- 关掉程序后，播放器拉起的相关进程会一起退出，不在后台偷偷占资源

---

## 支持本项目

Transub Player 是免费的本地播放器。若它帮到了你，可通过以下方式支持持续维护与更新：

- **[爱发电赞助](https://afdian.com/order/create?user_id=67555ba68b0411f1839e5254001e7c00&remark=&affiliate_code=)**（自愿）——也可在应用菜单「支持本项目…」打开同一入口
- 给仓库点 [Star](https://github.com/dlsandy/Transub-Player)、提交 Issue / PR，或把本项目分享给需要的人

赞助完全自愿：不赞助不影响任何功能；赞助后也不会解锁额外能力。与 [Transub](https://www.transub.cc) Pro 许可无关。

---

## 更新日志

见 [CHANGELOG.zh-CN.md](CHANGELOG.zh-CN.md)（中文，主稿）· [CHANGELOG.md](CHANGELOG.md) · [CHANGELOG.ja.md](CHANGELOG.ja.md) · [CHANGELOG.ko.md](CHANGELOG.ko.md)

产品命题：[docs/player-2.0-north-star.md](docs/player-2.0-north-star.md)

---

## 一句话

> 不只看得懂，还更好看 —— 字幕跟上这一秒，影调点亮这一幕。
