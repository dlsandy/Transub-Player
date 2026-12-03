# TEN VAD notice

Transub Player optionally ships Agora / TEN Framework **ten-vad** (`ten_vad.dll`) to skip near-silent ASR windows.

- Upstream: https://github.com/TEN-framework/ten-vad
- Fetch: `tools/fetch-ten-vad.ps1` → `native/ten-vad/`
- License: Apache-2.0 **with additional Agora terms** (see `native/ten-vad/LICENSE.txt`). Deploy only inside this application for end users; do not redistribute as a competing VAD service.

Settings → **TEN VAD 跳过静音窗**. First-run default follows local CPU / discrete GPU / RAM (`TenVadDefaults`). Missing DLL disables the toggle; recognition still works.
