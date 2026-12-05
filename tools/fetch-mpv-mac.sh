#!/usr/bin/env bash
# Fetch mpv into native/mpv for Transub Player Mac (Apple Silicon only).
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
DEST="${ROOT}/native/mpv"
mkdir -p "${DEST}"

ARCH="$(uname -m)"
if [[ "${ARCH}" != "arm64" && "${ARCH}" != "aarch64" ]]; then
  echo "ERROR: Apple Silicon (arm64) required; got ${ARCH}. Intel / Rosetta not supported." >&2
  exit 1
fi

install_from() {
  local src="$1"
  cp -f "${src}" "${DEST}/mpv"
  chmod +x "${DEST}/mpv"
  echo "mpv ready: ${DEST}/mpv (from ${src})"
}

if [[ -x "${DEST}/mpv" ]]; then
  echo "mpv already present: ${DEST}/mpv"
  exit 0
fi

if command -v brew >/dev/null 2>&1; then
  brew list mpv >/dev/null 2>&1 || brew install mpv
  PREFIX="$(brew --prefix mpv 2>/dev/null || true)"
  if [[ -n "${PREFIX}" && -x "${PREFIX}/bin/mpv" ]]; then
    install_from "${PREFIX}/bin/mpv"
    exit 0
  fi
fi

if command -v mpv >/dev/null 2>&1; then
  install_from "$(command -v mpv)"
  exit 0
fi

cat <<EOF >&2
Could not locate mpv. On Apple Silicon:
  brew install mpv
Then re-run: bash tools/fetch-mpv-mac.sh
EOF
exit 1
