#!/usr/bin/env bash
# Dev loop: fetch mpv → publish Engine (osx-arm64) → swift build → stage → run.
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

echo "==> Ensure mpv (Apple Silicon)"
bash "${ROOT}/tools/fetch-mpv-mac.sh"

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

echo "==> Stage Engine + mpv next to shell (${BIN_DIR})"
rsync -a "${ENGINE_OUT}/" "${BIN_DIR}/"
chmod +x "${BIN_DIR}/TransubPlayer.Engine" 2>/dev/null || true
if [[ -x "${ROOT}/native/mpv/mpv" ]]; then
  cp -f "${ROOT}/native/mpv/mpv" "${BIN_DIR}/mpv"
  chmod +x "${BIN_DIR}/mpv"
fi

# Thin .app so Dock / Cmd-Tab show the Transub Player icon during dev.
APP_DIR="${MAC_APP}/.build/TransubPlayer.app"
APP_CONTENTS="${APP_DIR}/Contents"
echo "==> Stage ${APP_DIR} (icon + binaries)"
rm -rf "${APP_DIR}"
mkdir -p "${APP_CONTENTS}/MacOS" "${APP_CONTENTS}/Resources"
cp -f "${SHELL_BIN}" "${APP_CONTENTS}/MacOS/TransubPlayerMac"
chmod +x "${APP_CONTENTS}/MacOS/TransubPlayerMac"
# Sidecars next to the executable
rsync -a "${BIN_DIR}/" "${APP_CONTENTS}/MacOS/" \
  --exclude 'TransubPlayerMac' \
  --exclude 'TransubPlayerMac_TransubPlayerMac.bundle' \
  --exclude '*.app'
# Bundle.module resolves under Contents/Resources for .app launches
if [[ -d "${BIN_DIR}/TransubPlayerMac_TransubPlayerMac.bundle" ]]; then
  rsync -a "${BIN_DIR}/TransubPlayerMac_TransubPlayerMac.bundle" "${APP_CONTENTS}/Resources/"
fi
if [[ ! -f "${ROOT}/tools/mac/AppIcon.icns" ]]; then
  bash "${ROOT}/tools/mac/make-app-icon.sh"
fi
cp -f "${ROOT}/tools/mac/AppIcon.icns" "${APP_CONTENTS}/Resources/AppIcon.icns"
cp -f "${ROOT}/tools/mac/Info.plist" "${APP_CONTENTS}/Info.plist"
/System/Library/Frameworks/CoreServices.framework/Frameworks/LaunchServices.framework/Support/lsregister -f "${APP_DIR}" >/dev/null 2>&1 || true
codesign -s - --force --deep "${APP_DIR}" >/dev/null 2>&1 || true

echo "==> Run ${APP_DIR}"
echo "    Playback: in-process libmpv (OpenGL). Requires: brew install mpv"
open "${APP_DIR}"
APP_BIN="${APP_CONTENTS}/MacOS/TransubPlayerMac"
while pgrep -f "${APP_BIN}" >/dev/null 2>&1; do
  sleep 1
done
