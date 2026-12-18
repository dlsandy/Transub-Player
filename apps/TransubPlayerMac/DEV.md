# Mac 本机开发调试（详细步骤）

面向：**日常在 Windows 改 Core/协议；最终在 Apple Silicon 上验壳 + Engine sidecar。**

Intel Mac / Rosetta **不支持**。Mac 壳为 SwiftUI + 进程内 libmpv + Engine sidecar（ASR/MT），功能面持续向 Windows 追平。

---

## 0. 你需要什么

| 项 | 要求 |
|----|------|
| 机器 | Apple Silicon（M1/M2/M3/M4…） |
| 系统 | macOS 14 Sonoma 或更新 |
| IDE/工具链 | Xcode 15+（含 Swift / CLT） |
| 运行时 | .NET **10** SDK |
| 源码 | 本仓库，含 `apps/TransubPlayerMac/`、`src/TransubPlayer.Engine/` |

协议说明：[player-engine-protocol.md](../../docs/player-engine-protocol.md)

---

## 1. 在 Mac 上确认架构

打开「终端」：

```bash
uname -m
# 必须输出：arm64

sw_vers
# ProductVersion 应 ≥ 14.x
```

若是 `x86_64`：当前官方不支持，请换 Apple Silicon 机器，不要用 Rosetta 硬跑。

---

## 2. 安装 Xcode

1. App Store 安装 **Xcode**（15 或更高），或从 [Apple Developer](https://developer.apple.com/xcode/) 下载。
2. 打开一次 Xcode，完成附加组件安装，同意许可。
3. 终端执行：

```bash
xcode-select -p
# 典型：/Applications/Xcode.app/Contents/Developer

sudo xcode-select -s /Applications/Xcode.app/Contents/Developer
sudo xcodebuild -license accept   # 若提示未同意许可

swift --version
# 应能打印 Swift 版本，无 “command not found”
```

若只有 Command Line Tools、没有完整 Xcode，SwiftUI 应用仍建议装完整 Xcode。

---

## 3. 安装 .NET 10 SDK

1. 打开：https://dotnet.microsoft.com/download  
2. 下载 **.NET 10 SDK** 的 **macOS Arm64** 安装包并安装。  
   （也可用 Homebrew：`brew install --cask dotnet-sdk`，注意装到的是否为 10.x。）
3. 新开一个终端窗口，验证：

```bash
dotnet --version
# 主版本应为 10.x（例如 10.0.xxx）

dotnet --list-sdks
# 列表里应有 10.0.x
```

若 `dotnet` 找不到：把安装器提示的路径加入 `PATH`，或注销/重开终端后再试。

---

## 4. 获取源码

任选一种。

**已有远程仓库：**

```bash
git clone <你的仓库 URL> Transub-Player
cd Transub-Player
git checkout 2.x    # 或你实际开发的分支
git pull
```

**从 Windows 拷贝/同步：** 保证 Mac 上有完整树，至少包含：

```text
apps/TransubPlayerMac/
src/TransubPlayer.Engine/
src/TransubPlayer.Core/
src/TransubPlayer.Core.Tests/
tools/pack-release-mac.sh
```

记下仓库根目录路径，下文记为 `$ROOT`。例如：

```bash
export ROOT="$HOME/src/Transub-Player"
cd "$ROOT"
```

---

## 5. 第一次冒烟（不必开 UI）

仍在 `$ROOT`：

```bash
cd "$ROOT"

# Core 单测（跨平台逻辑）
dotnet test src/TransubPlayer.Core.Tests/TransubPlayer.Core.Tests.csproj -c Release

# Engine 协议自检
dotnet run --project src/TransubPlayer.Engine/TransubPlayer.Engine.csproj -c Release -- --self-test
```

期望：

- 测试全部通过  
- 终端出现 `Engine self-test OK`（或事件里带 `self_test_ok`）

若这里失败：先修 Core/Engine，再谈 Swift 壳。多数协议问题在 Windows 上同样能复现。

---

## 6. 一键启动壳 + Engine（推荐）

仍在仓库根目录：

```bash
cd "$ROOT"
bash apps/TransubPlayerMac/dev-run.sh --self-test
```

脚本依次会：

1. 检查 `uname -m == arm64`、存在 `dotnet` / `swift`  
2. `dotnet publish` Engine → `dist/mac/engine/`（`osx-arm64`，self-contained）  
3. 跑 `--self-test`（因你加了该参数）  
4. 在 `apps/TransubPlayerMac` 执行 `swift build`  
5. 把 **整份** Engine 输出 rsync 到 Swift 产物目录（与 `TransubPlayerMac` 同级）  
6. **cd 到该目录** 再启动（`EngineClient` 用 `./TransubPlayer.Engine`）

首次 `publish` + `swift build` 可能较慢；成功后应弹出深色窗口，标题区为 **Transub Player**。

### 常用参数

| 参数 | 何时用 |
|------|--------|
| （无） | 改过 Engine 或第一次跑：重编 Engine + 壳并启动 |
| `--self-test` | 启动前再跑一遍 Engine 自检 |
| `--skip-engine` | **只改了 Swift**：跳过 publish，要求 `dist/mac/engine/` 已有产物 |
| `--release` | Swift 用 Release 配置 |

示例：

```bash
# 只动了 ContentView / EngineClient
bash apps/TransubPlayerMac/dev-run.sh --skip-engine

# 改完 C# Engine 后完整重跑
bash apps/TransubPlayerMac/dev-run.sh --self-test
```

---

## 7. UI 验收（每次上机必做）

窗口出来后：

1. 点 **Ping Engine**  
   - 成功：状态变为 **`Engine ready`**  
   - 失败：`Engine not running — place TransubPlayer.Engine beside the app`  
2. 点 **Shutdown Engine**  
3. 另开终端检查残留：

```bash
pgrep -lf TransubPlayer.Engine || echo "no engine process"
```

期望：Shutdown 后无本应用拉起的 `TransubPlayer.Engine`。关窗口后同样不应残留。

---

## 8. 推荐日常节奏

### A. Windows（每天改逻辑）

```powershell
cd "F:\Transub Player"

dotnet test src\TransubPlayer.Core.Tests\TransubPlayer.Core.Tests.csproj -c Release
dotnet run --project src\TransubPlayer.Engine\TransubPlayer.Engine.csproj -c Release -- --self-test
```

改协议字段时同步看 `docs/player-engine-protocol.md`。  
**不要**在 Windows 上编 Swift / 跑 `dev-run.sh`。

### B. 同步到 Mac

```bash
cd "$ROOT"
git pull
# 或你的同步方式（U 盘 / rsync / 云盘），确保分支一致
```

### C. Mac 验证

```bash
cd "$ROOT"
bash apps/TransubPlayerMac/dev-run.sh --self-test
# 然后 Ping → Shutdown → pgrep 检查
```

| 你改了什么 | Mac 上怎么跑 |
|------------|----------------|
| 仅 `TransubPlayer.Core` / `Engine` | 全量 `dev-run.sh --self-test`（不要 `--skip-engine`） |
| 仅 Swift 壳 | `dev-run.sh --skip-engine` |
| 协议文档 | 先 Windows `--self-test`，再 Mac Ping |

---

## 9. 不用脚本时的手工等价步骤

便于对照排错：

```bash
cd "$ROOT"

dotnet publish src/TransubPlayer.Engine/TransubPlayer.Engine.csproj \
  -c Release -r osx-arm64 --self-contained true \
  -o dist/mac/engine

dotnet run --project src/TransubPlayer.Engine/TransubPlayer.Engine.csproj \
  -c Release -- --self-test

cd apps/TransubPlayerMac
swift build
BIN="$(swift build --show-bin-path)"
echo "bin: $BIN"

# 必须拷整目录（DLL/原生依赖与可执行文件在一起），不要只拷一个二进制
rsync -a ../../dist/mac/engine/ "$BIN/"
chmod +x "$BIN/TransubPlayer.Engine"

# 必须在 BIN 目录启动，否则 ./TransubPlayer.Engine 找不到
cd "$BIN"
./TransubPlayerMac
```

---

## 10. 用 Xcode 调试壳（可选）

1. `open apps/TransubPlayerMac/Package.swift`（或 Xcode → Open）  
2. 选 scheme **TransubPlayerMac**，Destination 选 **My Mac**  
3. 先按第 9 节 publish + rsync Engine 到 `swift build --show-bin-path` 目录  
4. 编辑 Scheme → **Run** → **Options** → **Working Directory**  
   - 勾选 Custom，设为上述 `$BIN`（里面有 `TransubPlayer.Engine`）  
5. Run（⌘R），再 Ping Engine  

断点可打在 `EngineClient.swift` / `ContentView.swift`。C# Engine 侧用日志或另开终端对 stdin/stdout 测协议。

---

## 11. 排错

| 现象 | 处理 |
|------|------|
| `Apple Silicon (arm64) required` | 机器不是 arm64，或终端在 x86 翻译下；换 M 系列原生终端 |
| `dotnet SDK missing` / 版本不是 10 | 重装 .NET 10 Arm64 SDK，新开终端 |
| `swift / Xcode CLT missing` | 安装完整 Xcode，`xcode-select -s` 指向它 |
| Ping 失败 | 确认是用 `dev-run.sh` 启动；或手工在 `$BIN` 下启动；检查同目录是否有 `TransubPlayer.Engine` 及大量 DLL |
| `TransubPlayer.Engine not found` + `--skip-engine` | 去掉该参数重跑，或先成功 publish 一次 |
| `permission denied` 跑 Engine | `chmod +x dist/mac/engine/TransubPlayer.Engine` 及 `$BIN` 内同名文件 |
| Gatekeeper 拦截 | 开发机：系统设置 → 隐私与安全性 → 仍要打开；或 `xattr -cr` 对该目录（仅本机开发） |
| `rsync: command not found` | 装 Xcode CLT 或 `brew install rsync` |

单独测 Engine 是否能起（不经过 Swift）：

```bash
cd "$ROOT/dist/mac/engine"
./TransubPlayer.Engine
# 应先打出一行 JSON ready；Ctrl+C 结束
# 或：echo '{"op":"ping"}' | ./TransubPlayer.Engine
```

---

## 12. 当前能力 / 尚未具备

**已具备：** mpv 嵌入播放、Engine Whisper CoreML ASR、托管 llama-server MT（自动下载）、设置/模型下载进度、播放列表/收藏/URL、1/2/3、外挂字幕优先、LUT/增强、**场景影调 + 扩展调色**（色温/阴影/高光等，按住 Y 对比）、LAN/托盘/录制、退出清理。

**明确不做（本阶段）：** Transub 成片交接；RTX VSR（NVIDIA only）。

**相对 Windows 仍偏瘦：** Live ASR / TenVad、seek 进空白自动重识别、高质量 seek 缩略图条、多语言 UI 包、LAN Web UI 精修。

公证 `.dmg` CI 仍待（`tools/pack-release-mac.sh` 可组 `.app`）。

---

## 13. 最短检查清单（打印用）

- [ ] `uname -m` → `arm64`  
- [ ] Xcode + `swift --version` OK  
- [ ] `dotnet --version` → 10.x  
- [ ] `bash tools/fetch-mpv-mac.sh` → `native/mpv/mpv`  
- [ ] `dotnet test` Core.Tests 通过  
- [ ] `dotnet run … -- --self-test` → `Engine self-test OK`  
- [ ] `bash apps/TransubPlayerMac/dev-run.sh --self-test` 弹出窗口  
- [ ] Open 本地片 → 有画面与声音  
- [ ] 1 / 2 / 3 切换字幕模式（有旁路 SRT 时可见）  
- [ ] 关窗 → 无残留 `TransubPlayer.Engine` / `mpv`  
