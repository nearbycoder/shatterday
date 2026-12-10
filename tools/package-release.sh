#!/usr/bin/env bash
# Package the platform builds in builds/ into release assets (zips via bsdtar, which keeps the .app symlinks) whose names match the download
# buttons on the site (site/index.html → data-asset="...").
#   tools/package-release.sh            → builds/release/*
#   tools/package-release.sh --upload vX.Y.Z   → also `gh release create` (or upload to an existing tag)
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
B="$ROOT/builds"
OUT="$B/release"
rm -rf "$OUT"; mkdir -p "$OUT"

pack_dir() { # <src dir> <zip name> [exclude glob]
  local src="$1" name="$2"
  [ -d "$src" ] || { echo "skip $name (no $src)"; return; }
  bsdtar -a -cf "$OUT/$name" -C "$src" --exclude '*_BackUpThisFolder_ButDontShipItWithYourGame' --exclude '*_BurstDebugInformation_DoNotShip' .
  echo "packed $name ($(du -h "$OUT/$name" | cut -f1))"
}

pack_dir "$B/windows" "Shatterday-Windows-x64.zip"
if [ -d "$B/macos/Shatterday.app" ]; then
  bsdtar -a -cf "$OUT/Shatterday-macOS.zip" -C "$B/macos" Shatterday.app && echo "packed Shatterday-macOS.zip ($(du -h "$OUT/Shatterday-macOS.zip" | cut -f1))"
fi
if [ -d "$B/linux" ]; then
  tar -C "$B/linux" --exclude='*_BackUpThisFolder_ButDontShipItWithYourGame' --exclude='*_BurstDebugInformation_DoNotShip' --exclude='./builds' --exclude='*.log' \
      -czf "$OUT/Shatterday-Linux-x64.tar.gz" . && echo "packed Shatterday-Linux-x64.tar.gz ($(du -h "$OUT/Shatterday-Linux-x64.tar.gz" | cut -f1))"
fi
[ -f "$B/android/Shatterday.apk" ] && cp "$B/android/Shatterday.apk" "$OUT/Shatterday-Android.apk" && echo "copied Shatterday-Android.apk"
pack_dir "$B/ios/xcode" "Shatterday-iOS-Xcode.zip"

(cd "$OUT" && sha256sum * > SHA256SUMS.txt)
echo "→ $OUT"

if [ "${1:-}" = "--upload" ]; then
  TAG="${2:?usage: --upload <tag>}"
  if gh release view "$TAG" >/dev/null 2>&1; then
    gh release upload "$TAG" "$OUT"/* --clobber
  else
    gh release create "$TAG" "$OUT"/* --title "SHATTERDAY $TAG" --notes-file "$ROOT/docs/RELEASE_NOTES.md"
  fi
fi
