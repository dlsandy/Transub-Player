#!/usr/bin/env bash
# Build tools/mac/AppIcon.icns from the brand PNG (src/TransubPlayer/Assets/app.png).
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
SRC="${ROOT}/src/TransubPlayer/Assets/app.png"
OUT_DIR="${ROOT}/tools/mac"
ICONSET="${OUT_DIR}/AppIcon.iconset"
ICNS="${OUT_DIR}/AppIcon.icns"
RES="${ROOT}/apps/TransubPlayerMac/Sources/TransubPlayerMac/Resources"

if [[ ! -f "${SRC}" ]]; then
  echo "ERROR: missing ${SRC}" >&2
  exit 1
fi

rm -rf "${ICONSET}"
mkdir -p "${ICONSET}" "${RES}"

make_size() {
  local name="$1" px="$2"
  sips -z "${px}" "${px}" "${SRC}" --out "${ICONSET}/${name}" >/dev/null
}

make_size "icon_16x16.png" 16
make_size "icon_16x16@2x.png" 32
make_size "icon_32x32.png" 32
make_size "icon_32x32@2x.png" 64
make_size "icon_128x128.png" 128
make_size "icon_128x128@2x.png" 256
make_size "icon_256x256.png" 256
make_size "icon_256x256@2x.png" 512
make_size "icon_512x512.png" 512
make_size "icon_512x512@2x.png" 1024

iconutil -c icns "${ICONSET}" -o "${ICNS}"
rm -rf "${ICONSET}"

cp -f "${SRC}" "${RES}/AppIcon.png"
cp -f "${ICNS}" "${RES}/AppIcon.icns"
sips -z 18 18 "${SRC}" --out "${RES}/TrayIcon.png" >/dev/null

echo "Wrote ${ICNS}"
echo "Synced ${RES}/AppIcon.png AppIcon.icns TrayIcon.png"
