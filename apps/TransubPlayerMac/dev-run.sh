#!/usr/bin/env bash
# Dev loop: publish Engine (osx-arm64) → swift build → stage Engine beside shell → run.
# Apple Silicon only. Usage: bash apps/TransubPlayerMac/dev-run.sh [--skip-engine] [--self-test] [--release]
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
MAC_APP="${ROOT}/apps/TransubPlayerMac"
ENGINE_OUT="${ROOT}/dist/mac/engine"
ENGINE_CSPROJ="${ROOT}/src/TransubPlayer.Engine/TransubPlayer.Engine.csproj"
RID=osx-arm64

SKIP_ENGINE=0
RUN_SELF_TEST=0
SWIFT_CONFIG=debug

for arg in "$@"; do
  case "$arg" in
    --skip-engine) SKIP_ENGINE=1 ;;
    --self-test) RUN_SELF_TEST=1 ;;
    --release) SWIFT_CONFIG=release ;;
    -h|--help)
      echo "Usage: bash apps/TransubPlayerMac/dev-run.sh [--skip-engine] [--self-test] [--release]"
      exit 0
      ;;
    *)
      echo "Unknown arg: $arg" >&2
      exit 2
      ;;
  esac
done

ARCH="$(uname -m)"
if [[ "$ARCH" != "arm64" ]]; then
  echo "ERROR: Apple Silicon (arm64) required; got ${ARCH}. Intel / Rosetta not supported." >&2
  exit 1
fi

if ! command -v dotnet >/dev/null 2>&1; then
  echo "ERROR: dotnet SDK missing (.NET 10+)." >&2
  exit 1
fi
if ! command -v swift >/dev/null 2>&1; then
  echo "ERROR: swift / Xcode CLT missing." >&2
  exit 1
fi

if [[ "$SKIP_ENGINE" -eq 0 ]]; then
  echo "==> Publish TransubPlayer.Engine (${RID})"
  dotnet publish "${ENGINE_CSPROJ}" \
    -c Release -r "${RID}" --self-contained true \
    -o "${ENGINE_OUT}"
else
  echo "==> Skip Engine publish (--skip-engine)"
  if [[ ! -x "${ENGINE_OUT}/TransubPlayer.Engine" && ! -f "${ENGINE_OUT}/TransubPlayer.Engine" ]]; then
    echo "ERROR: ${ENGINE_OUT}/TransubPlayer.Engine not found; drop --skip-engine." >&2
    exit 1
  fi
fi

if [[ "$RUN_SELF_TEST" -eq 1 ]]; then
  echo "==> Engine --self-test"
  dotnet run --project "${ENGINE_CSPROJ}" -c Release -- --self-test
fi

echo "==> swift build (-c ${SWIFT_CONFIG})"
cd "${MAC_APP}"
if [[ "$SWIFT_CONFIG" == "release" ]]; then
  swift build -c release
else
  swift build
fi

BIN_DIR="$(swift build $([[ "$SWIFT_CONFIG" == "release" ]] && echo "-c release") --show-bin-path)"
SHELL_BIN="${BIN_DIR}/TransubPlayerMac"
if [[ ! -x "${SHELL_BIN}" ]]; then
  echo "ERROR: Swift binary missing at ${SHELL_BIN}" >&2
  exit 1
fi

echo "==> Stage Engine next to shell (${BIN_DIR})"
# Self-contained publish needs DLLs beside the executable. Do not --delete:
# that would wipe TransubPlayerMac and other SwiftPM outputs in BIN_DIR.
rsync -a "${ENGINE_OUT}/" "${BIN_DIR}/"
chmod +x "${BIN_DIR}/TransubPlayer.Engine" 2>/dev/null || true

echo "==> Run (cwd=${BIN_DIR}; Ping Engine in UI)"
echo "    EngineClient resolves ./TransubPlayer.Engine from cwd."
cd "${BIN_DIR}"
exec ./TransubPlayerMac
