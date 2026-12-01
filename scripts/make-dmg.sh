#!/usr/bin/env bash
# Builds build/Dumpcito.app, then a drag-to-Applications disk image and its SHA-256.
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$ROOT"

"$ROOT/scripts/build-app.sh"

STAGE="$(mktemp -d)"
trap 'rm -rf "$STAGE"' EXIT
cp -R build/Dumpcito.app "$STAGE/Dumpcito.app"
ln -s /Applications "$STAGE/Applications"

rm -f build/Dumpcito.dmg build/Dumpcito.dmg.sha256
# `hdiutil create -srcfolder` can fail with "Resource busy" (it attaches a device). makehybrid + convert never attaches.
if ! hdiutil create -volname "Dumpcito" -srcfolder "$STAGE" -ov -format UDZO build/Dumpcito.dmg >/dev/null 2>&1; then
  RAW="$(mktemp -d)/raw.dmg"
  hdiutil makehybrid -hfs -hfs-volume-name "Dumpcito" -o "$RAW" "$STAGE" >/dev/null
  hdiutil convert "$RAW" -format UDZO -o build/Dumpcito.dmg >/dev/null
  rm -f "$RAW"
fi
(cd build && shasum -a 256 Dumpcito.dmg > Dumpcito.dmg.sha256)
echo "Built build/Dumpcito.dmg"
cat build/Dumpcito.dmg.sha256
