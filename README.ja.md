# Transub Player

<p>
  <a href="https://github.com/dlsandy/Transub-Player/releases"><img src="https://img.shields.io/github/v/release/dlsandy/Transub-Player?display_name=tag&logo=github" alt="Release"></a>
  <a href="https://github.com/dlsandy/Transub-Player/releases"><img src="https://img.shields.io/github/downloads/dlsandy/Transub-Player/total?logo=github" alt="Downloads"></a>
  <a href="https://github.com/dlsandy/Transub-Player/stargazers"><img src="https://img.shields.io/github/stars/dlsandy/Transub-Player" alt="Stars"></a>
  <img src="https://img.shields.io/badge/RTX%20VSR-%E8%B6%85%E5%88%86-76B900?logo=nvidia&logoColor=white" alt="NVIDIA RTX 動画超解像">
  <a href="https://github.com/dlsandy/Transub-Player"><img src="https://img.shields.io/badge/platform-Windows%2010%2F11-0078D6?logo=windows&logoColor=white" alt="Windows"></a>
  <img src="https://img.shields.io/badge/macOS-Apple%20Silicon-000000?logo=apple&logoColor=white" alt="macOS Apple Silicon">
  <a href="https://dotnet.microsoft.com/"><img src="https://img.shields.io/badge/.NET-10.0-512BD4?logo=dotnet&logoColor=white" alt=".NET"></a>
</p>

<p>
  <img src="https://img.shields.io/badge/Live%20MT-8%20targets-ff6b35" alt="8の訳出対象">
  <img src="https://img.shields.io/badge/%E7%AE%80%E4%B8%AD-CHS-DE2910" alt="簡体字中国語">
  <img src="https://img.shields.io/badge/%E7%B9%81%E4%B8%AD-CHT-DE2910" alt="繁体字中国語">
  <img src="https://img.shields.io/badge/%E6%97%A5%E6%9C%AC%E8%AA%9E-JA-BC002D" alt="日本語">
  <img src="https://img.shields.io/badge/%ED%95%9C%EA%B5%AD%EC%96%B4-KO-003478" alt="한국어">
  <img src="https://img.shields.io/badge/English-EN-00247D" alt="English">
  <img src="https://img.shields.io/badge/Espa%C3%B1ol-ES-AA151B" alt="Español">
  <img src="https://img.shields.io/badge/Portugu%C3%AAs-PT--BR-009C3B" alt="Português (Brasil)">
  <img src="https://img.shields.io/badge/%D0%A0%D1%83%D1%81%D1%81%D0%BA%D0%B8%D0%B9-RU-D52B1E" alt="Русский">
</p>

[English](README.md) | [简体中文](README.zh-CN.md) | [日本語](README.ja.md) | [한국어](README.ko.md)

**わかるだけじゃない。もっと美しく見える。**

いま見ている一秒に追いつくリアルタイム字幕翻訳と、画面を引き上げるシーン調色・LUT。  
洋画、ドラマ、アニメ——字幕ファイルがなくても、まずは視聴できます。開くと映像がすぐ表示され、読みやすい字幕がすぐ後から追いつきます。

<p align="center">
  <img src="docs/images/cover.jpg" alt="Transub Player — 再生しながら二言語字幕を表示" width="900">
</p>

> Transub Player 字幕プレーヤー · **2.x**（現在 [2.1.0](CHANGELOG.ja.md)）· Windows · macOS Apple Silicon（早期）  

> [GitHub](https://github.com/dlsandy/Transub-Player/releases) または [GitCode](https://gitcode.com/AndyDai/TransubPlayer/releases) から Windows インストーラーまたはポータブル版をダウンロード。アプリ内の「更新を確認」からもアップグレードできます。Mac は [`apps/TransubPlayerMac/README.md`](apps/TransubPlayerMac/README.md)。

---

## 2.x の見どころ

| 機能 | 体感できること |
| --- | --- |
| **遅延ジャンプ** | 適応ウィンドウ + 再生位置優先の ASR/MT で、見ている一秒に字幕が追いつきやすい |
| **リアルタイム字幕翻訳** | 訳出：簡体／繁体中国語・日・韓・英・西・葡（ブラジル）・露；訳文 · 原文 · 二言語をワンクリック；翻訳が落ちても原文は続く |
| **シーン調色** | 現在の画から自動推定（再生中フォロー可）；好みと強度を記憶；手動スライダー + 3D LUT も可 |
| **画質強化** | `E` でオフ / 軽量 / 強化（シャープ・デバンド・高品質スケール）；調色と併用可 |
| **本格ライブ認識** | 配信 / 開放ストリーム / 画面キャプチャのローリング ASR（OFF 可）；任意で TEN VAD |
| **プロセス内 libmpv** | Windows は D3D11 でプロセス内描画、`mpv.exe` 起動なし；終了できれい |
| **macOS Apple Silicon** | 早期の SwiftUI + Engine sidecar：シーン調色／LUT、ASR/MT 管理 DL、セットアップウィザード（Intel／Rosetta 非対応） |

---

## 選ばれる理由

**見ながら字幕が出る**  
内蔵 Whisper でリアルタイム生成。進捗が一目でわかります。大きく遅れているときは再生位置から再認識できます（手動の「ここから認識」も可）。

**訳文 · 原文 · 二言語をワンクリック**  
気軽に見るなら訳文、学習するなら二言語。翻訳がまだでも原文字幕で再生は続き、視聴は中断しません。ショートカット `1` / `2` / `3`。

**訳出対象と UI 言語**  
再生中にソース／訳出を切り替え——簡体／繁体中国語、日本語、韓国語、英語、スペイン語、ポルトガル語（ブラジル）、ロシア語。UI も同じセット（簡体／繁体／EN／ES／PT-BR／JA／KO／RU）。ファイル名からソース言語を推測でき、「自動」は複数窓の探測で補正できます。

**調色 · LUT · 画質**  
右クリック「調色」：シーン調色（画から推定、フォロー可）+ 明るさ / コントラスト / 彩度 + 内蔵 / カスタム 3D LUT（`.cube` / `.3dl` / `.hald`）。画質強化は調色と重ねられます。カクつくときは強化をオフまたは軽量へ。

**配信も再生、録画もできる**  
一般的なネットワーク配信 URL を直接再生。あとで見返したいときはワンクリックでローカル録画。総尺が分かる VOD ストリームはシークバー対応。

**スマホでスキャン再生**  
コントロールバーの Wi‑Fi 入口と共有フォルダ。リアルタイム字幕は PC の Whisper／翻訳が生成。ページで訳文／原文／二言語／オフを切替。トレイへ最小化しても LAN と認識は続きます。

**Transub と連携**  
[Transub](https://www.transub.cc) で高品質字幕を生成すると、準備完了後にプレーヤーが再生を案内します。成片級の整形・品質検査は Transub 側です。

---

## こんな方に

- すぐ外国語コンテンツを理解したいが、字幕サイトを探し回りたくない  
- 手元に字幕がなく、「1 本見るため」に重い作業をしたくない  
- 字幕の追いつきと、画面の快適さ（調色 / LUT / 強化）の両方を求める  
- 「公開できる完成字幕か」より「見続けられるか」を重視する  

公開向けの中国語字幕、本格的な整形・品質検査が必要な場合は、連携製品 [Transub](https://www.transub.cc) をご利用ください。

---

## ダウンロードと開始

1. [GitHub Releases](https://github.com/dlsandy/Transub-Player/releases) または [GitCode Releases](https://gitcode.com/AndyDai/TransubPlayer/releases) から入手（アプリ内「更新を確認」も可）：
   - **インストーラー**（推奨）：`TransubPlayer-*-win-x64-setup.exe` — 次へで完了
   - **ポータブル**：`TransubPlayer-*-win-x64.zip` — 解凍して `TransubPlayer.exe` を実行
2. SmartScreen で「PC が保護されました」と出たら、「詳細情報」→「実行」
3. 初回セットアップウィザードで推奨設定を完了（よく使う動画形式の関連付けも可）
4. 動画を開くかドロップ。認識 / 翻訳モデル未導入なら案内に従ってダウンロードし、見ながら字幕を開始

> 動画と同じフォルダーに字幕ファイルがあれば優先して読み込みます。必要ならいつでも「ライブ字幕」に戻せます。  
> インストール版の設定とモデルは `%LocalAppData%\Transub Player\data\`、ポータブル版は実行ファイル横の `data\` です。

### 3 ステップ

1. ローカル動画を開く／ドロップ（または配信 URL を開く）
2. 字幕が出るのを待ち、映像に合わせて視聴；必要なら「調色」で画を整える
3. 必要に応じて切替：訳文 / 原文 / 二言語（`1` / `2` / `3`）

---

## 主なショートカット


| 操作 | キー |
| --- | --- |
| 開く | Ctrl+O |
| 再生 / 一時停止 | Space · 画面クリック |
| 巻き戻し / 早送り | ← / → |
| 訳文 / 原文 / 二言語 | 1 / 2 / 3 |
| 字幕を遅らせる / 進める | Z / X |
| 字幕の表示 / 非表示 | V |
| 画質強化（オフ / 軽量 / 強化） | E |
| プレイリスト | L |
| 次 / 前 | N / P |
| フルスクリーン | F · F11 · Enter · ダブルクリック |
| スクリーンショット | S |
| ミュート | M |
| フルスクリーン解除 | Esc |


その他は右クリックメニューと設定（UI 言語、ファイル関連付け、字幕の見た目、モデル導入、シーン調色の好みなど）から。

---

## 仕組み


| 層 | 技術 |
| --- | --- |
| シェル | Windows：WPF · macOS：SwiftUI（Apple Silicon） |
| 映像描画 | プロセス内 libmpv（Windows D3D11 · Mac OpenGL） |
| 音声認識 | 内蔵 Whisper（whisper.cpp / GGML turbo、必要時にダウンロード；Mac は Engine sidecar） |
| 翻訳 | llama-server + Hy-MT / TranslateGemma GGUF（必要時；Mac は Engine 管理） |
| 共有コア | `TransubPlayer.Core` + ヘッドレス Engine（窓分割、カバレッジ、SRT、番号付き MT…） |


メイン経路：**ローカル動画を開く → できるだけ早く読める字幕 → 訳文は降格可能 → 調色は任意 → 終了したらきれい。**

---

## ソースからビルド

要件：Windows + .NET SDK。初回は libmpv とモデル取得のためネットワークが必要です。

```powershell
powershell -ExecutionPolicy Bypass -File tools\fetch-mpv.ps1
powershell -ExecutionPolicy Bypass -File tools\fetch-ten-vad.ps1
dotnet run --project src\TransubPlayer\TransubPlayer.csproj
```

公開リポジトリは一部の正式版モジュール（サイト専用ライブ解決、同梱 AV 域語彙）を意図的に含みません。境界は [docs/oss-boundary.md](docs/oss-boundary.md)。公式パッケージはメンテナー環境の私有 `release-only/` オーバーレイで構築します。

リリースをパッケージ（Player + libmpv + 内蔵 Whisper、モデル重みは含まず）。出力先は `artifacts\pack\`（setup + ポータブル zip。[Inno Setup 6](https://jrsoftware.org/isinfo.php) が入っている場合のみ setup を生成）：

```powershell
powershell -ExecutionPolicy Bypass -File tools\pack-release.ps1
# ポータブルのみ / setup のみ：
# powershell -ExecutionPolicy Bypass -File tools\pack-release.ps1 -Target Portable
# powershell -ExecutionPolicy Bypass -File tools\pack-release.ps1 -Target Setup
```

初回認識：設定 → モデル → whisper turbo をダウンロード。

---

## システム要件

- Windows 10 / 11（64 ビット）；macOS Apple Silicon（早期シェル — Mac README 参照）
- 初回は認識 / 翻訳モデルのダウンロードにインターネットが必要（準備後はオフライン再生可）
- GPU 加速は任意（自動または手動。複数 GPU 時は設定 → 詳細で認識用 GPU を指定可能）。ディスクリート GPU なしでも利用可

---

## ヒント

- 字幕は映像より**少し遅れて**出ます——ライブ生成では普通の挙動です。大きく遅れているときは再生位置から自動で再認識できます
- 目標は「わかる・追いやすい」であり、公開品質の完成字幕ではありません
- 翻訳モデルがなくても、原文字幕で視聴を続けられます
- シーン調色は初期オフ；調色パネルで手動 ON（任意で「開くときに有効」）；好み / 強度は作品ごとに記憶可
- 終了すると、プレーヤーが起動した関連プロセスも一緒に終了し、裏でリソースを占有しません

---

## プロジェクトを支援

Transub Player は無料のローカルプレーヤーです。役に立った場合は、継続的な保守を次の方法で支えてください：

- **[愛発電で支援](https://afdian.com/order/create?user_id=67555ba68b0411f1839e5254001e7c00&remark=&affiliate_code=)**（任意）——アプリメニューの「プロジェクトを支援…」と同じ入口です
- リポジトリに [Star](https://github.com/dlsandy/Transub-Player)、Issue / PR、または必要な人への共有

スポンサーは任意です。しなくても機能は制限されず、しても追加機能は付きません。[Transub](https://www.transub.cc) Pro とは別です。

---

## 更新履歴

[CHANGELOG.ja.md](CHANGELOG.ja.md) · [CHANGELOG.zh-CN.md](CHANGELOG.zh-CN.md) · [CHANGELOG.md](CHANGELOG.md) · [CHANGELOG.ko.md](CHANGELOG.ko.md)

プロダクト命題：[docs/player-2.0-north-star.md](docs/player-2.0-north-star.md)

---

## 一言で

> わかるだけじゃない。もっと美しく見える —— 字幕はこの一秒に追いつき、調色はこの一幕を引き上げる。
