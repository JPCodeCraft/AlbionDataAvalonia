#!/bin/bash
# Gives the whole macOS .app bundle an ad-hoc signature (no Apple certificate needed).
#
# Without this only the main executable carries the ad-hoc signature that .NET adds, the bundle
# itself is not sealed, and macOS calls a downloaded copy "damaged" with no way to open it other
# than removing the quarantine flag in Terminal. A sealed ad-hoc bundle gets the normal
# "could not verify" prompt instead, which players can clear in
# System Settings > Privacy & Security > Open Anyway.
#
# Usage: scripts/sign-macos-app.sh path/to/AFMDataClient_MacOS.app
set -euo pipefail

app="${1:?usage: sign-macos-app.sh path/to/App.app}"
app="${app%/}"
main_executable="$app/Contents/MacOS/$(basename "$app" .app)"

if [[ ! -f "$main_executable" ]]; then
  echo "Main executable not found: $main_executable" >&2
  exit 1
fi

# codesign treats everything in Contents/MacOS as code, so each file there (the native libraries
# and the data files the app reads beside its executable) is signed on its own before the bundle
# is sealed. The bundle signature covers the main executable.
find "$app/Contents/MacOS" -type f ! -path "$main_executable" -print0 |
  while IFS= read -r -d '' file; do
    codesign --force --sign - --timestamp=none "$file"
  done

codesign --force --sign - --timestamp=none "$app"
codesign --verify --deep --strict --verbose=2 "$app"
