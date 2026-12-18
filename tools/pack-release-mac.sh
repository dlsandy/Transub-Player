#!/usr/bin/env bash
# Pack Transub Player Mac (Apple Silicon only). Run on macos-arm64.
#
# Usage:
#   bash tools/pack-release-mac.sh          # .app only
#   bash tools/pack-release-mac.sh --dmg    # .app + DMG
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="${ROOT}/dist/mac"
APP_ROOT="${OUT}/TransubPlayer.app/Contents"
RID=osx-arm64
MAC_APP="${ROOT}/apps/TransubPlayerMac"
MAKE_DMG=0

for arg in "$@"; do
  case "$arg" in
    --dmg) MAKE_DMG=1 ;;
    -h|--help)
      echo "Usage: bash tools/pack-release-mac.sh [--dmg]"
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

bash "${ROOT}/tools/fetch-mpv-mac.sh"

echo "==> Publish TransubPlayer.Engine (${RID})"
dotnet publish "${ROOT}/src/TransubPlayer.Engine/TransubPlayer.Engine.csproj" \
  -c Release -r "${RID}" --self-contained true \
  -o "${OUT}/engine"

echo "==> swift build -c release"
cd "${MAC_APP}"
swift build -c release
BIN_DIR="$(swift build -c release --show-bin-path)"

echo "==> Assemble TransubPlayer.app"
rm -rf "${OUT}/TransubPlayer.app"
mkdir -p "${APP_ROOT}/MacOS" "${APP_ROOT}/Resources/engine" "${APP_ROOT}/Resources/mpv"
cp -f "${BIN_DIR}/TransubPlayerMac" "${APP_ROOT}/MacOS/TransubPlayerMac"
chmod +x "${APP_ROOT}/MacOS/TransubPlayerMac"
rsync -a "${OUT}/engine/" "${APP_ROOT}/Resources/engine/"
chmod +x "${APP_ROOT}/Resources/engine/TransubPlayer.Engine" 2>/dev/null || true
# Also place Engine next to executable for EngineClient auxiliary lookup.
rsync -a "${OUT}/engine/" "${APP_ROOT}/MacOS/"
if [[ -x "${ROOT}/native/mpv/mpv" ]]; then
  cp -f "${ROOT}/native/mpv/mpv" "${APP_ROOT}/MacOS/mpv"
  cp -f "${ROOT}/native/mpv/mpv" "${APP_ROOT}/Resources/mpv/mpv"
  chmod +x "${APP_ROOT}/MacOS/mpv" "${APP_ROOT}/Resources/mpv/mpv"
fi

if [[ -f "${ROOT}/tools/mac/Info.plist" ]]; then
  cp -f "${ROOT}/tools/mac/Info.plist" "${APP_ROOT}/Info.plist"
else
  cat > "${APP_ROOT}/Info.plist" <<'PLIST'
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleName</key><string>Transub Player</string>
  <key>CFBundleIdentifier</key><string>app.transub.player</string>
  <key>CFBundleExecutable</key><string>TransubPlayerMac</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleIconFile</key><string>AppIcon</string>
  <key>LSMinimumSystemVersion</key><string>14.0</string>
  <key>NSHighResolutionCapable</key><true/>
</dict>
</plist>
PLIST
fi

# App icon (Dock / Finder / Get Info)
if [[ ! -f "${ROOT}/tools/mac/AppIcon.icns" ]]; then
  bash "${ROOT}/tools/mac/make-app-icon.sh"
fi
cp -f "${ROOT}/tools/mac/AppIcon.icns" "${APP_ROOT}/Resources/AppIcon.icns"
# SPM resource bundle must live under Contents/Resources for Bundle.module
if [[ -d "${BIN_DIR}/TransubPlayerMac_TransubPlayerMac.bundle" ]]; then
  rsync -a "${BIN_DIR}/TransubPlayerMac_TransubPlayerMac.bundle" "${APP_ROOT}/Resources/"
fi

# Ad-hoc sign so copied binaries + libmpv linkage load under launch services.
codesign -s - --force --deep "${OUT}/TransubPlayer.app" 2>/dev/null || true

echo "Bundled: ${OUT}/TransubPlayer.app"
echo "Note: playback uses Homebrew libmpv (brew install mpv); external mpv --wid is not used on macOS."
echo "Notarization: notarytool + stapler (configure Apple ID in CI secrets)."
echo "Intel Mac / osx-x64: NOT SUPPORTED."

if [[ "${MAKE_DMG}" -eq 1 ]]; then
  bash "${ROOT}/tools/pack-dmg-mac.sh"
fi
