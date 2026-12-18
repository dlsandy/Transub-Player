#!/usr/bin/env bash
# Build a drag-to-Applications DMG for Transub Player (Apple Silicon).
#
# Usage:
#   bash tools/pack-dmg-mac.sh           # use existing dist/mac/TransubPlayer.app
#   bash tools/pack-dmg-mac.sh --pack    # rebuild .app first via pack-release-mac.sh
#
# Output:
#   dist/mac/TransubPlayer-<version>-mac-arm64.dmg
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="${ROOT}/dist/mac"
APP="${OUT}/TransubPlayer.app"
DO_PACK=0

for arg in "$@"; do
  case "$arg" in
    --pack) DO_PACK=1 ;;
    -h|--help)
      echo "Usage: bash tools/pack-dmg-mac.sh [--pack]"
      echo "  --pack   rebuild TransubPlayer.app before creating the DMG"
      exit 0
      ;;
    *)
      echo "Unknown arg: $arg" >&2
      exit 2
      ;;
  esac
done

ARCH="$(uname -m)"
if [[ "${ARCH}" != "arm64" ]]; then
  echo "ERROR: Apple Silicon (arm64) required; got ${ARCH}." >&2
  exit 1
fi

if [[ "${DO_PACK}" -eq 1 ]] || [[ ! -d "${APP}" ]]; then
  if [[ ! -d "${APP}" ]]; then
    echo "==> TransubPlayer.app missing — running pack-release-mac.sh"
  else
    echo "==> Rebuilding TransubPlayer.app (--pack)"
  fi
  bash "${ROOT}/tools/pack-release-mac.sh"
fi

if [[ ! -d "${APP}" ]]; then
  echo "ERROR: ${APP} not found after pack." >&2
  exit 1
fi

VERSION="$(
  /usr/libexec/PlistBuddy -c 'Print :CFBundleShortVersionString' "${APP}/Contents/Info.plist" 2>/dev/null \
    || plutil -extract CFBundleShortVersionString raw "${APP}/Contents/Info.plist" 2>/dev/null \
    || echo "0.0.0"
)"
DMG_NAME="TransubPlayer-${VERSION}-mac-arm64.dmg"
DMG_PATH="${OUT}/${DMG_NAME}"
VOL_NAME="Transub Player ${VERSION}"

STAGE="$(mktemp -d "${TMPDIR:-/tmp}/transub-dmg.XXXXXX")"
cleanup() {
  rm -rf "${STAGE}"
}
trap cleanup EXIT

echo "==> Stage DMG contents"
# ditto preserves resource forks / code-sign metadata better than cp -R.
ditto "${APP}" "${STAGE}/Transub Player.app"
ln -s /Applications "${STAGE}/Applications"

echo "==> Create ${DMG_NAME}"
rm -f "${DMG_PATH}"

# Direct compressed image — no RW remount (more reliable across macOS versions).
# Finder still shows App + Applications alias for drag-install.
hdiutil create \
  -volname "${VOL_NAME}" \
  -srcfolder "${STAGE}" \
  -ov \
  -format UDZO \
  -imagekey zlib-level=9 \
  "${DMG_PATH}"

# Ad-hoc sign the DMG (helps some Gatekeeper paths; notarization still separate).
codesign -s - --force "${DMG_PATH}" 2>/dev/null || true

SIZE="$(du -h "${DMG_PATH}" | awk '{print $1}')"
echo "DMG: ${DMG_PATH} (${SIZE})"
echo "Install: open the DMG → drag Transub Player into Applications."
echo "Note: playback still needs Homebrew libmpv (brew install mpv) until libmpv is bundled."
echo "Notarization not included — use notarytool + stapler for public distribution."
