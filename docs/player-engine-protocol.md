# Player Engine Protocol (2.0)

Headless `TransubPlayer.Engine` and in-proc Windows Core share this job surface.
Transport: **newline-delimited JSON** on stdin/stdout (CLI), or named pipe / local TCP later with the same payloads.

## Commands (client → engine)

| op | fields | meaning |
|----|--------|---------|
| `open` | `media`, `src?`, `tgt?`, `profile?`, `translate?`, `startFrom?`, `live?` | Start / replace subtitle job |
| `seek` | `position` | Playhead moved; scheduler may partial-restart |
| `cancel` | | Cancel current job (keep process) |
| `shutdown` | | ReleaseGpu + exit |
| `ping` | | Liveness |

## Events (engine → client)

| op | fields | meaning |
|----|--------|---------|
| `ready` | `version` | Engine up |
| `src_frontier` | `seconds` | Source SRT coverage |
| `zh_frontier` | `seconds` | Translation coverage |
| `need_model` | `kind`, `id` | Missing ASR/MT weights |
| `degraded` | `reason` | e.g. MT down → source only |
| `status` | `text` | Human-readable (Loc key or plain) |
| `error` | `message` | Fail; playback may continue |
| `done` | `media` | VOD job finished |
| `pong` | | Reply to ping |

## Artifacts

Align with `PreviewPaths`:

```
{dataRoot}/preview/{hash}/
  source.srt | *.preview.srt | dual / display sidecars
```

Hash rules stay identical to Windows Player so Transub handoff works.

## Settings subset (open payload)

- `translate` bool
- `tgt` language tag
- `watchStrategy`: `watch_along` | `wait_translation`
- `live` bool → use LiveAsrSession rolling windows

## Platform notes

- Windows Player may call Core **in-process** (no IPC required).
- Mac SwiftUI **must** speak this protocol to `TransubPlayer.Engine` (`osx-arm64`).
- `shutdown` must release Whisper / llama before process exit (resource-lifecycle).

## Version

`protocolVersion`: **1** (bump on breaking field changes).
