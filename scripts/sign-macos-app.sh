#!/bin/bash
# Seals the macOS .app bundle with an ad-hoc signature (no Apple certificate needed).
#
# Without this only the main executable carries the ad-hoc signature that .NET adds, the bundle
# itself is not sealed, and macOS calls a downloaded copy "damaged" with no way to open it other
# than removing the quarantine flag in Terminal. A sealed ad-hoc bundle gets the normal
# "Apple could not verify" prompt instead, which players clear in
# System Settings > Privacy & Security > Open Anyway.
#
# codesign treats every file in Contents/MacOS as code. Signing a data file stores its signature in
# extended attributes, which some unzip tools drop, so the data files (settings defaults, assets,
# debug symbols) move to Contents/Resources and Contents/MacOS keeps a symlink to each. The app
# still finds them next to its executable.
#
# Usage: scripts/sign-macos-app.sh path/to/AFMDataClient_MacOS.app
set -euo pipefail

app="${1:?usage: sign-macos-app.sh path/to/App.app}"
app="${app%/}"
macos_dir="$app/Contents/MacOS"
resources_dir="$app/Contents/Resources"
main_executable="$macos_dir/$(basename "$app" .app)"

if [[ ! -f "$main_executable" ]]; then
  echo "Main executable not found: $main_executable" >&2
  exit 1
fi

is_mach_o() { [[ -f "$1" && ! -L "$1" ]] && file -b "$1" | grep -q "Mach-O"; }

mkdir -p "$resources_dir"
for entry in "$macos_dir"/*; do
  name=$(basename "$entry")
  [[ -L "$entry" ]] && continue
  is_mach_o "$entry" && continue
  if [[ -d "$entry" ]] && find "$entry" -type f -exec file -b {} + | grep -q "Mach-O"; then
    echo "Native code inside $entry: move it out of Contents/MacOS before signing." >&2
    exit 1
  fi
  if [[ -e "$resources_dir/$name" ]]; then
    echo "Contents/Resources already has $name" >&2
    exit 1
  fi
  mv "$entry" "$resources_dir/$name"
  ln -s "../Resources/$name" "$entry"
done

# Sign the native libraries, then seal the bundle (which signs the main executable).
for entry in "$macos_dir"/*; do
  [[ "$entry" == "$main_executable" ]] && continue
  if is_mach_o "$entry"; then
    codesign --force --sign - --timestamp=none "$entry"
  fi
done
codesign --force --sign - --timestamp=none "$app"
codesign --verify --deep --strict --verbose=2 "$app"
