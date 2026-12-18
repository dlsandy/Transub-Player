# Player Engine Protocol (2.0)

Headless `TransubPlayer.Engine` and in-proc Windows Core share this job surface.
Transport: **newline-delimited JSON** on stdin/stdout (CLI), or named pipe / local TCP later with the same payloads.

## Commands (client → engine)

| op | fields | meaning |
|----|--------|---------|
| `open` | `media`, `src?`, `tgt?`, `profile?`, `translate?`, `managed_mt?`, `translate_model_id?`, `startFrom?`, `live?`, `duration?`, `llm_base_url?`, `data_root?` | Start / replace subtitle job |
| `seek` | `position` | Playhead moved (ack); hard restart = new `open` + `start_from` |
| `cancel` | | Cancel current job (keep process) |
| `shutdown` | | ReleaseGpu + exit |
| `ping` | | Liveness |
| `download_model` | `kind`=`asr` \| `mt`, `id?` / `translate_model_id?` | Download Whisper turbo, or llama-server + selected MT GGUF |
| `ensure_mt` | `data_root?`, `llm_base_url?`, `managed_mt?`, `translate_model_id?` | Spawn managed llama-server for selected GGUF; emit `mt_ready` |
| `configure` | `data_root?`, `llm_base_url?`, `managed_mt?`, `translate_model_id?` | Persist runtime paths / MT model policy |

## Events (engine → client)

| op | fields | meaning |
|----|--------|---------|
| `ready` | `version` | Engine up |
| `src_frontier` | `seconds`, `path?` | Source SRT coverage |
| `zh_frontier` | `seconds`, `path?` | Translation coverage |
| `need_model` | `kind`, `id` | Missing ASR/MT weights |
| `degraded` | `reason` | e.g. MT down → source only |
| `status` | `text` | Human-readable |
| `error` | `message` | Fail; playback may continue |
| `done` | `media`, `path?` | VOD job finished |
| `pong` | | Reply to ping |

## Artifacts

```
{dataRoot}/preview/{hash12}/
  {stem}.srt
  {stem}.{tgt}.preview.srt   # tgt = TranslateTargetCodes.FileSuffix (zh / zh-Hant / en / …)
  {stem}.dual.preview.srt
  {stem}.display.srt
  asr.done
```

`hash12` / `stem` / filenames: **only** define in `TransubPlayer.Core.PreviewLayout` (+ `TranslateTargetCodes`).  
Windows `PreviewPaths` is a thin facade; Mac prefers Engine event `path`, with disk fallback mirroring the same rules.

## Shared-core boundary (Win / Mac)

| Put in Core / Engine | Keep in platform shell |
| --- | --- |
| Protocol ops/fields, coverage policy, preview layout, MT target codes | WPF / SwiftUI chrome, hotkeys, mpv render |
| ASR/MT job semantics & degrade reasons | Playlist / tray / LAN UI richness |
| Artifact path emission (`src_frontier.path`, `zh_frontier.path`) | Sidecar *discovery* next to media files |

Rules:

1. Change layout or target codes in Core first; update Engine emit + Swift only if protocol fields change.
2. Mac must prefer protocol `path` over re-hashing when present.
3. New ASR/MT behavior goes through Engine + Core ports; avoid growing a second full pipeline in the shell.
4. Shared VOD chunk grid: `VodAsrSessionCursor` + `AdaptiveChunkPolicy`. Shared SRT bytes: `SrtWriter` / `PreviewArtifactFlusher`. Shared numbered MT HTTP: `OpenAiNumberedMtClient`.

## Platform notes

- Windows Player may call Core **in-process** (no IPC required); path APIs still go through Core `PreviewLayout`.
- Mac SwiftUI **must** speak this protocol to `TransubPlayer.Engine` (`osx-arm64`).
- Mac ASR uses Whisper.net CoreML → CPU.
- Mac MT: Engine can **manage** llama-server (Metal `osx-arm64`) + TranslateGemma GGUF under `{dataRoot}/advanced-llm` (default port **39281**). External OpenAI-compatible URL still works (`TRANSUB_PRO_LLM_BASE_URL` / `llm_base_url`).
- `shutdown` must release Whisper / managed llama before process exit.

## Version

`protocolVersion`: **1** (bump on breaking field changes).
