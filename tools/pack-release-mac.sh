#!/usr/bin/env bash
# Pack Transub Player Mac (Apple Silicon only). Run on macos-arm64.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="${ROOT}/dist/mac"
RID=osx-arm64

echo "Publishing TransubPlayer.Engine (${RID})..."
dotnet publish "${ROOT}/src/TransubPlayer.Engine/TransubPlayer.Engine.csproj" \
  -c Release -r "${RID}" --self-contained true \
  -o "${OUT}/engine"

echo "SwiftPM build is performed in Xcode / swift build on Apple Silicon."
echo "Bundle layout:"
echo "  TransubPlayer.app/Contents/MacOS/TransubPlayerMac"
echo "  TransubPlayer.app/Contents/MacOS/TransubPlayer.Engine  (or Resources/engine/)"
echo "Notarization: notarytool + stapler (configure Apple ID in CI secrets)."
echo "Intel Mac / osx-x64: NOT SUPPORTED."
