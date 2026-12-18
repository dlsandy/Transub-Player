# Transub Player

<p>
  <a href="https://github.com/dlsandy/Transub-Player/releases"><img src="https://img.shields.io/github/v/release/dlsandy/Transub-Player?display_name=tag&logo=github" alt="Release"></a>
  <a href="https://github.com/dlsandy/Transub-Player/releases"><img src="https://img.shields.io/github/downloads/dlsandy/Transub-Player/total?logo=github" alt="Downloads"></a>
  <a href="https://github.com/dlsandy/Transub-Player/stargazers"><img src="https://img.shields.io/github/stars/dlsandy/Transub-Player" alt="Stars"></a>
  <img src="https://img.shields.io/badge/RTX%20VSR-%E8%B6%85%E5%88%86-76B900?logo=nvidia&logoColor=white" alt="NVIDIA RTX 비디오 초해상">
  <a href="https://github.com/dlsandy/Transub-Player"><img src="https://img.shields.io/badge/platform-Windows%2010%2F11-0078D6?logo=windows&logoColor=white" alt="Windows"></a>
  <img src="https://img.shields.io/badge/macOS-Apple%20Silicon-000000?logo=apple&logoColor=white" alt="macOS Apple Silicon">
  <a href="https://dotnet.microsoft.com/"><img src="https://img.shields.io/badge/.NET-10.0-512BD4?logo=dotnet&logoColor=white" alt=".NET"></a>
</p>

<p>
  <img src="https://img.shields.io/badge/Live%20MT-8%20targets-ff6b35" alt="번역 대상 8종">
  <img src="https://img.shields.io/badge/%E7%AE%80%E4%B8%AD-CHS-DE2910" alt="간체 중국어">
  <img src="https://img.shields.io/badge/%E7%B9%81%E4%B8%AD-CHT-DE2910" alt="번체 중국어">
  <img src="https://img.shields.io/badge/%E6%97%A5%E6%9C%AC%E8%AA%9E-JA-BC002D" alt="日本語">
  <img src="https://img.shields.io/badge/%ED%95%9C%EA%B5%AD%EC%96%B4-KO-003478" alt="한국어">
  <img src="https://img.shields.io/badge/English-EN-00247D" alt="English">
  <img src="https://img.shields.io/badge/Espa%C3%B1ol-ES-AA151B" alt="Español">
  <img src="https://img.shields.io/badge/Portugu%C3%AAs-PT--BR-009C3B" alt="Português (Brasil)">
  <img src="https://img.shields.io/badge/%D0%A0%D1%83%D1%81%D1%81%D0%BA%D0%B8%D0%B9-RU-D52B1E" alt="Русский">
</p>

[English](README.md) | [简体中文](README.zh-CN.md) | [日本語](README.ja.md) | [한국어](README.ko.md)

**이해하기만 하지 마세요. 더 멋지게 보세요.**

지금 보고 있는 그 초에 맞춰 따라오는 실시간 자막 번역, 화면을 끌어올리는 장면 톤과 LUT.  
외국 영화, 드라마, 애니——자막 파일이 없어도 먼저 볼 수 있습니다. 열면 화면이 바로 나오고, 읽기 쉬운 자막이 곧 따라붙습니다.

<p align="center">
  <img src="docs/images/cover.jpg" alt="Transub Player — 시청 중 실시간 이중 언어 자막" width="900">
</p>

> Transub Player 자막 플레이어 · **2.x** (현재 [2.1.0](CHANGELOG.ko.md)) · Windows · macOS Apple Silicon(초기)  

> [GitHub](https://github.com/dlsandy/Transub-Player/releases) 또는 [GitCode](https://gitcode.com/AndyDai/TransubPlayer/releases)에서 Windows 설치 프로그램이나 포터블 패키지를 받으세요. 앱 안의「업데이트 확인」으로도 업그레이드할 수 있습니다. Mac은 [`apps/TransubPlayerMac/README.md`](apps/TransubPlayerMac/README.md).

---

## 2.x 하이라이트

| 기능 | 체감 |
| --- | --- |
| **지연 점프** | 적응형 창 + 재생 위치 우선 ASR/MT로, 보고 있는 그 초에 자막이 더 빨리 따라옴 |
| **실시간 자막 번역** | 번역 대상: 간체/번체 중국어·일·한·영·스·포르투갈어(브라질)·러시아어; 번역 · 원문 · 이중 언어 한 번에 전환; 번역이 안 돼도 원문은 계속 |
| **장면 톤** | 현재 화면에서 자동 추정(재생 중 따라가기 가능); 취향·강도 기억; 수동 슬라이더 + 3D LUT |
| **화질 향상** | `E`로 끄기 / 가볍게 / 향상(샤픈·디밴드·고품질 스케일); 장면 톤과 함께 사용 |
| **진짜 라이브 인식** | 라이브 / 개방 스트림 / 화면 캡처 롤링 ASR(끌 수 있음); 선택적 TEN VAD |
| **프로세스 내 libmpv** | Windows는 D3D11 프로세스 내 렌더, `mpv.exe` 없음; 종료하면 깨끗 |
| **macOS Apple Silicon** | 초기 SwiftUI + Engine sidecar: 장면 톤/LUT, ASR/MT 관리 다운로드, 설정 마법사(Intel/Rosetta 미지원) |

---

## 왜 Transub Player인가

**보면서 자막이 생성됩니다**  
내장 Whisper로 실시간 생성. 진행 상태가 보입니다. 많이 처지면 재생 위치부터 다시 인식할 수 있습니다(수동 「여기서 인식」도 가능).

**번역 · 원문 · 이중 언어, 한 번에 전환**  
편하게 볼 때는 번역, 학습할 때는 이중 언어. 번역이 아직 없어도 원문 자막으로 재생은 이어지고, 시청은 끊기지 않습니다. 단축키 `1` / `2` / `3`.

**번역 대상과 UI 언어**  
재생 중 소스/번역을 전환——간체/번체 중국어, 일본어, 한국어, 영어, 스페인어, 포르투갈어(브라질), 러시아어. UI도 같은 세트(간체/번체/EN/ES/PT-BR/JA/KO/RU). 파일 이름으로 소스 언어를 추정하고, 「자동」은 다중 창 탐지로 보정할 수 있습니다.

**장면 톤 · LUT · 화질**  
우클릭「조색」: 장면 톤(화면에서 추정, 따라가기 가능) + 밝기 / 대비 / 채도 + 내장 / 사용자 3D LUT(`.cube` / `.3dl` / `.hald`). 화질 향상은 톤과 겹칠 수 있습니다. 끊기면 향상을 끄기나 가볍게로.

**스트리밍 재생과 녹화**  
일반적인 네트워크 스트림 URL을 바로 재생합니다. 나중에 다시 보고 싶다면 한 번에 로컬로 녹화. 총 길이를 아는 VOD 스트림은 시크 바를 지원합니다.

**휴대폰 스캔 재생**  
컨트롤 바 Wi‑Fi 진입과 공유 폴더. 실시간 자막은 PC Whisper/번역이 만듭니다. 웹에서 번역/원문/이중/끄기를 전환할 수 있고, 트레이로 최소화해도 LAN과 인식은 계속됩니다.

**Transub와 깊이 연동**  
[Transub](https://www.transub.cc)로 고품질 자막을 만들면, 준비된 뒤 플레이어가 재생을 안내합니다. 배포급 정제·품질 검사는 Transub 쪽입니다.

---

## 이런 분께

- 외국어 콘텐츠를 당장 이해하고 싶지만, 자막 사이트를 헤매고 싶지 않은 분  
- 자막이 없고, 「한 편 보려고」 무거운 작업을 하고 싶지 않은 분  
- 자막이 따라오면서, 화면도 더 편하게(장면 톤 / LUT / 향상) 보고 싶은 분  
- 「배포용 완성 자막인가」보다 「계속 볼 수 있는가」가 더 중요한 분  

배포 가능한 중국어 자막, 본격 정제·품질 검사가 필요하면 연계 제품 [Transub](https://www.transub.cc)를 사용하세요.

---

## 다운로드와 시작

1. [GitHub Releases](https://github.com/dlsandy/Transub-Player/releases) 또는 [GitCode Releases](https://gitcode.com/AndyDai/TransubPlayer/releases)에서 받기 (앱 안 「업데이트 확인」도 가능):
   - **설치 프로그램** (권장): `TransubPlayer-*-win-x64-setup.exe` — 다음만 누르면 완료
   - **포터블**: `TransubPlayer-*-win-x64.zip` — 압축 해제 후 `TransubPlayer.exe` 실행
2. SmartScreen이 「PC를 보호했습니다」라고 하면 「추가 정보」→「실행」
3. 최초 설정 마법사에서 권장 설정을 완료 (자주 쓰는 동영상 형식 연결 가능)
4. 영상을 열거나 끌어다 놓기. 인식 / 번역 모델이 없으면 안내에 따라 받은 뒤 실시간 자막 시작

> 영상과 같은 폴더에 자막 파일이 있으면 우선 불러옵니다. 필요하면 언제든 「라이브 자막」으로 되돌릴 수 있습니다.  
> 설치판 설정·모델은 `%LocalAppData%\Transub Player\data\`, 포터블은 실행 파일 옆 `data\`입니다.

### 세 단계

1. 로컬 영상을 열거나 끌어다 놓기 (또는 스트림 URL 열기)
2. 자막이 나오면 화면에 맞춰 시청; 필요하면 「조색」으로 화면을 다듬기
3. 필요 시 전환: 번역 / 원문 / 이중 언어 (`1` / `2` / `3`)

---

## 자주 쓰는 단축키


| 동작 | 키 |
| --- | --- |
| 열기 | Ctrl+O |
| 재생 / 일시정지 | Space · 화면 클릭 |
| 뒤로 / 앞으로 | ← / → |
| 번역 / 원문 / 이중 언어 | 1 / 2 / 3 |
| 자막 지연 / 앞당김 | Z / X |
| 자막 표시 / 숨김 | V |
| 화질 향상 (끄기 / 가볍게 / 향상) | E |
| 재생 목록 | L |
| 다음 / 이전 | N / P |
| 전체 화면 | F · F11 · Enter · 더블클릭 |
| 스크린샷 | S |
| 음소거 | M |
| 전체 화면 종료 | Esc |


더 많은 옵션은 우클릭 메뉴와 설정(UI 언어, 파일 연결, 자막 모양, 모델 설치, 장면 톤 취향 등)에 있습니다.

---

## 작동 방식


| 계층 | 기술 |
| --- | --- |
| 셸 | Windows: WPF · macOS: SwiftUI (Apple Silicon) |
| 영상 렌더링 | 프로세스 내 libmpv (Windows D3D11 · Mac OpenGL) |
| 음성 인식 | 내장 Whisper (whisper.cpp / GGML turbo, 필요 시 다운로드; Mac은 Engine sidecar) |
| 번역 | llama-server + Hy-MT / TranslateGemma GGUF (필요 시; Mac은 Engine 관리) |
| 공유 코어 | `TransubPlayer.Core` + 헤드리스 Engine (창 분할, 커버리지, SRT, 번호 MT…) |


핵심 경로: **로컬 영상 열기 → 가능한 한 빨리 읽을 수 있는 자막 → 번역은 내려갈 수 있음 → 톤은 선택 → 종료하면 깨끗하게.**

---

## 소스에서 빌드

요구 사항: Windows + .NET SDK. 최초에는 libmpv와 모델 수신을 위해 네트워크가 필요합니다.

```powershell
powershell -ExecutionPolicy Bypass -File tools\fetch-mpv.ps1
powershell -ExecutionPolicy Bypass -File tools\fetch-ten-vad.ps1
dotnet run --project src\TransubPlayer\TransubPlayer.csproj
```

공개 트리는 일부 정식판 모듈(사이트 전용 라이브 해석, 동봉 AV 도메인 어휘)을 의도적으로 빼 둡니다. 경계는 [docs/oss-boundary.md](docs/oss-boundary.md). 공식 패키지는 유지자 환경의 비공개 `release-only/` 오버레이로 빌드합니다.

릴리스 패키징 (Player + libmpv + 내장 Whisper, 모델 가중치 미포함). 출력은 `artifacts\pack\` (setup + 포터블 zip. setup 생성에는 [Inno Setup 6](https://jrsoftware.org/isinfo.php) 필요):

```powershell
powershell -ExecutionPolicy Bypass -File tools\pack-release.ps1
# 포터블만 / setup만:
# powershell -ExecutionPolicy Bypass -File tools\pack-release.ps1 -Target Portable
# powershell -ExecutionPolicy Bypass -File tools\pack-release.ps1 -Target Setup
```

최초 인식: 설정 → 모델 → whisper turbo 다운로드.

---

## 시스템 요구 사항

- Windows 10 / 11 (64비트); macOS Apple Silicon(초기 셸 — Mac README 참고)
- 최초에는 인식 / 번역 모델 다운로드용 인터넷 필요 (준비 후에는 오프라인 재생 가능)
- GPU 가속은 선택 (자동 또는 수동. 여러 GPU가 있으면 설정 → 고급에서 인식용 GPU 지정 가능). 외장 GPU 없이도 사용 가능

---

## 팁

- 자막은 화면보다 **조금 늦게** 나옵니다 — 실시간 생성에서는 정상입니다. 많이 처지면 재생 위치부터 자동 재인식할 수 있습니다
- 목표는 「이해하고 따라갈 수 있음」이며, 배포급 완성 자막이 아닙니다
- 번역 모델이 없어도 원문 자막으로 시청을 이어갈 수 있습니다
- 장면 톤은 기본 끔; 조색 패널에서 수동으로 켬(선택 「열 때 자동 켜기」); 취향 / 강도는 작품별로 기억 가능
- 종료하면 플레이어가 띄운 관련 프로세스도 함께 종료되어, 백그라운드에 남지 않습니다

---

## 프로젝트 지원

Transub Player는 무료 로컬 플레이어입니다. 도움이 되었다면 지속 유지를 위해 다음으로 지원할 수 있습니다:

- **[애발전에서 후원](https://afdian.com/order/create?user_id=67555ba68b0411f1839e5254001e7c00&remark=&affiliate_code=)** (자발적) — 앱 메뉴 「프로젝트 지원…」과 같은 링크
- 저장소에 [Star](https://github.com/dlsandy/Transub-Player), Issue / PR, 또는 필요한 분께 공유

후원은 완전히 자발적입니다. 하지 않아도 기능에 영향이 없고, 해도 추가 기능은 없습니다. [Transub](https://www.transub.cc) Pro와는 무관합니다.

---

## 변경 기록

[CHANGELOG.ko.md](CHANGELOG.ko.md) · [CHANGELOG.zh-CN.md](CHANGELOG.zh-CN.md) · [CHANGELOG.md](CHANGELOG.md) · [CHANGELOG.ja.md](CHANGELOG.ja.md)

제품 명제: [docs/player-2.0-north-star.md](docs/player-2.0-north-star.md)

---

## 한 줄로

> 이해하기만 하지 마세요. 더 멋지게 보세요 —— 자막은 그 초에 따라오고, 장면 톤은 그 장면을 끌어올립니다.
