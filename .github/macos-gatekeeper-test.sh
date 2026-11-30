#!/bin/bash
# TEMPORARY test (not for beta/master): what macOS Gatekeeper does with each macOS build after it is
# downloaded from the web. Compares the current release zip with a zip signed by scripts/sign-macos-app.sh.
# Usage: macos-gatekeeper-test.sh <arm64|x64> <signed zip from the build job>
set -uo pipefail

arch="$1"
built_zip="$2"
app_name=AFMDataClient_MacOS
release_tag="v.0.59.1.0-beta"
report="$RUNNER_TEMP/report"
work="$RUNNER_TEMP/work"
mkdir -p "$report" "$work"
summary="$report/summary.txt"

log() { echo "$*" | tee -a "$summary"; }
# Run a command with a time limit (macOS has no timeout command).
limit() { local secs="$1"; shift; perl -e 'alarm shift; exec @ARGV' "$secs" "$@"; }

cat > "$work/dump.applescript" <<'OSA'
on run argv
	set procName to item 1 of argv
	set out to ""
	tell application "System Events"
		if not (exists process procName) then return "no process " & procName
		tell process procName
			repeat with w in windows
				set wn to ""
				try
					set wn to name of w as text
				end try
				set out to out & "window: " & wn & linefeed
				try
					set els to entire contents of w
				on error
					set els to {}
				end try
				repeat with e in els
					try
						set r to role of e
						if r is in {"AXStaticText", "AXButton", "AXHeading", "AXTextArea", "AXTextField"} then
							set n to ""
							set v to ""
							set d to ""
							try
								set n to name of e as text
							end try
							try
								set v to value of e as text
							end try
							try
								set d to description of e as text
							end try
							set out to out & r & " | " & n & " | " & v & " | " & d & linefeed
						end if
					end try
				end repeat
			end repeat
		end tell
	end tell
	return out
end run
OSA

cat > "$work/windows.applescript" <<'OSA'
set out to ""
tell application "System Events"
	repeat with p in (every process)
		try
			set c to count of windows of p
			if c > 0 then set out to out & (name of p as text) & " (" & c & " windows)" & linefeed
		end try
	end repeat
end tell
return out
OSA

cat > "$work/click.applescript" <<'OSA'
on run argv
	set procName to item 1 of argv
	tell application "System Events"
		if not (exists process procName) then return "no process"
		tell process procName
			repeat with w in windows
				repeat with b in (buttons of w)
					try
						set bn to name of b as text
						if bn is in {"Done", "Cancel", "OK"} then
							click b
							return "clicked " & bn
						end if
					end try
				end repeat
			end repeat
		end tell
	end tell
	return "no button"
end run
OSA

cat > "$work/open-anyway.applescript" <<'OSA'
on run argv
	set doClick to (count of argv) > 0
	tell application "System Events"
		tell process "System Settings"
			repeat with e in (entire contents of window 1)
				try
					if role of e is "AXButton" and (name of e as text) contains "Open Anyway" then
						try
							perform action "AXScrollToVisible" of e
						end try
						if doClick then
							click e
							return "clicked Open Anyway"
						end if
						return "found Open Anyway button"
					end if
				end try
			end repeat
		end tell
	end tell
	return "no Open Anyway button in the accessibility tree"
end run
OSA

log "== Runner"
sw_vers | tee -a "$summary"
log "machine: $(uname -m), testing the $arch zip"
log "Gatekeeper before: $(spctl --status 2>&1)"
if ! spctl --status 2>&1 | grep -q "enabled"; then
  sudo spctl --global-enable 2>&1 || sudo spctl --master-enable 2>&1
  log "Gatekeeper after enabling: $(spctl --status 2>&1)"
fi

curl -sSL -o "$work/release.zip" \
  "https://github.com/JPCodeCraft/AlbionDataAvalonia/releases/download/$release_tag/${app_name}_$arch.app.zip"

# Variant "links": data files moved to Contents/Resources with symlinks left in Contents/MacOS, debug files
# dropped, so no file needs a signature stored in extended attributes (which plain unzip tools lose).
mkdir -p "$work/links"
ditto -x -k "$work/release.zip" "$work/links"
la="$work/links/$app_name.app"
rm -f "$la/Contents/MacOS/"*.pdb "$la/Contents/MacOS/"*.xml
mv "$la/Contents/MacOS/DefaultAppSettings.json" "$la/Contents/MacOS/DefaultUserSettings.json" "$la/Contents/Resources/"
mv "$la/Contents/MacOS/Assets" "$la/Contents/Resources/Assets"
(cd "$la/Contents/MacOS" && ln -s ../Resources/DefaultAppSettings.json DefaultAppSettings.json \
  && ln -s ../Resources/DefaultUserSettings.json DefaultUserSettings.json && ln -s ../Resources/Assets Assets)
for f in "$la/Contents/MacOS/"*.dylib; do codesign --force --sign - "$f" >> "$report/links-sign.txt" 2>&1; done
codesign --force --sign - "$la" >> "$report/links-sign.txt" 2>&1
log "links: bundle sign rc=$? $(tail -1 "$report/links-sign.txt")"
(cd "$work/links" && ditto -c -k --sequesterRsrc --keepParent "$app_name.app" "$work/links.zip")

cp "$built_zip" "$work/built.zip"

verify_extracts() {
  local variant="$1" zip="$2"
  for tool in ditto unzip; do
    local d="$work/x-$variant-$tool"
    mkdir -p "$d"
    if [[ "$tool" == ditto ]]; then ditto -x -k "$zip" "$d"; else unzip -q "$zip" -d "$d"; fi
    codesign --verify --deep --strict --verbose=2 "$d/$app_name.app" > "$report/$variant-verify-$tool.txt" 2>&1
    log "[$variant] codesign verify after $tool extraction: rc=$? $(tr '\n' ' ' < "$report/$variant-verify-$tool.txt" | cut -c1-300)"
  done
}

gatekeeper() {
  local variant="$1" zip="$2" click="${3:-}"
  local dl="$HOME/Downloads/gk-$variant"
  local app="$dl/$app_name.app"
  log ""
  log "== $variant"
  mkdir -p "$dl"
  cp "$zip" "$dl/$app_name.zip"
  xattr -w com.apple.quarantine "0083;$(printf %x "$(date +%s)");Safari;$(uuidgen)" "$dl/$app_name.zip"

  # Unzip the way Safari and a double-click do, so the quarantine flag spreads to every file.
  open -g -a "Archive Utility" "$dl/$app_name.zip"
  for _ in $(seq 1 60); do
    [[ -f "$app/Contents/Info.plist" ]] && break
    sleep 2
  done
  sleep 5
  killall "Archive Utility" 2>/dev/null
  if [[ ! -f "$app/Contents/Info.plist" ]]; then
    log "[$variant] Archive Utility did not extract; using ditto and copying the quarantine flag to every file"
    ditto -x -k "$dl/$app_name.zip" "$dl"
    local q
    q=$(xattr -p com.apple.quarantine "$dl/$app_name.zip")
    find "$app" -exec xattr -w com.apple.quarantine "$q" {} \;
  else
    log "[$variant] extracted with Archive Utility"
  fi
  log "[$variant] quarantine on the app: $(xattr -p com.apple.quarantine "$app" 2>&1)"
  log "[$variant] xattrs on DefaultAppSettings.json: $(xattr "$app/Contents/MacOS/DefaultAppSettings.json" 2>&1 | tr '\n' ' ')"

  codesign -dvv "$app" > "$report/$variant-codesign-info.txt" 2>&1
  log "[$variant] signature: $(grep -E '^(Signature|TeamIdentifier|Sealed Resources|Info.plist)' "$report/$variant-codesign-info.txt" | tr '\n' ' ')"
  codesign --verify --deep --strict --verbose=2 "$app" > "$report/$variant-verify.txt" 2>&1
  log "[$variant] codesign verify: rc=$? $(tr '\n' ' ' < "$report/$variant-verify.txt" | cut -c1-300)"
  spctl -a -vvv -t exec "$app" > "$report/$variant-spctl.txt" 2>&1
  log "[$variant] spctl: $(tr '\n' ' ' < "$report/$variant-spctl.txt")"
  if command -v syspolicy_check > /dev/null; then
    syspolicy_check distribution "$app" > "$report/$variant-syspolicy_check.txt" 2>&1
    log "[$variant] syspolicy_check: $(tr '\n' ' ' < "$report/$variant-syspolicy_check.txt" | cut -c1-600)"
  fi

  local start
  start=$(date '+%Y-%m-%d %H:%M:%S')
  # open waits until the Gatekeeper prompt is answered, so it runs in the background.
  (limit 120 open "$app" > "$report/$variant-open.txt" 2>&1; echo "open rc=$?" >> "$report/$variant-open.txt") &
  sleep 15
  screencapture -x "$report/$variant-1-dialog.png"
  log "[$variant] windows: $(limit 60 osascript "$work/windows.applescript" 2>&1 | tr '\n' ' ')"
  limit 180 osascript "$work/dump.applescript" CoreServicesUIAgent > "$report/$variant-dialog.txt" 2>&1
  log "[$variant] dialog: $(tr '\n' ' ' < "$report/$variant-dialog.txt")"
  log "[$variant] app running: $(pgrep -f "$app_name.app/Contents/MacOS" | tr '\n' ' ' || true)"
  log show --start "$start" --style compact \
    --predicate 'process == "syspolicyd" OR process == "CoreServicesUIAgent" OR process == "XprotectService"' \
    > "$report/$variant-log.txt" 2>&1
  log "[$variant] dismiss: $(limit 60 osascript "$work/click.applescript" CoreServicesUIAgent 2>&1)"
  pkill -f "$app_name.app/Contents/MacOS" 2>/dev/null
  sleep 3

  open "x-apple.systempreferences:com.apple.settings.PrivacySecurity.extension"
  sleep 10
  log "[$variant] settings: $(limit 180 osascript "$work/open-anyway.applescript" 2>&1)"
  sleep 2
  limit 180 osascript "$work/dump.applescript" "System Settings" > "$report/$variant-settings.txt" 2>&1
  log "[$variant] settings text about the app: $(grep -i -E 'open anyway|blocked|AFMDataClient|damaged' "$report/$variant-settings.txt" | tr '\n' ' ')"
  screencapture -x "$report/$variant-2-settings.png"
  if [[ -n "$click" ]]; then
    log "[$variant] $(limit 180 osascript "$work/open-anyway.applescript" click 2>&1)"
    sleep 8
    screencapture -x "$report/$variant-4-after-open-anyway.png"
    log "[$variant] windows after Open Anyway: $(limit 60 osascript "$work/windows.applescript" 2>&1 | tr '\n' ' ')"
    for p in CoreServicesUIAgent "System Settings" SecurityAgent; do
      limit 180 osascript "$work/dump.applescript" "$p" > "$report/$variant-after-open-anyway-$p.txt" 2>&1
      log "[$variant] $p after Open Anyway: $(tr '\n' ' ' < "$report/$variant-after-open-anyway-$p.txt" | cut -c1-600)"
    done
  fi
  limit 30 osascript -e 'quit app "System Settings"' 2>/dev/null
  killall "System Settings" 2>/dev/null
  sleep 3
}

launch_unquarantined() {
  local variant="$1" zip="$2"
  local d="$work/run-$variant"
  mkdir -p "$d"
  ditto -x -k "$zip" "$d"
  xattr -dr com.apple.quarantine "$d/$app_name.app" 2>/dev/null
  local data="$HOME/Library/Application Support/AFMDataClient"
  rm -rf "$data"
  (limit 60 open "$d/$app_name.app" > "$report/$variant-run-open.txt" 2>&1) &
  sleep 30
  screencapture -x "$report/$variant-3-running.png"
  log "[$variant] without quarantine, app process after 30 s: $(pgrep -f "$d/$app_name.app/Contents/MacOS" | tr '\n' ' ' || true)"
  log "[$variant] app data files: $(cd "$data" 2>/dev/null && find . -maxdepth 2 | tr '\n' ' ')"
  local latest
  latest=$(ls -t "$data/logs/"* 2>/dev/null | head -1)
  [[ -n "$latest" ]] && cp "$latest" "$report/$variant-app-log.txt"
  log "[$variant] app log errors: $(grep -i -E 'error|exception|fatal' "$report/$variant-app-log.txt" 2>/dev/null | head -5 | tr '\n' ' ' | cut -c1-600)"
  pkill -f "$d/$app_name.app/Contents/MacOS" 2>/dev/null
  sleep 3
}

log ""
log "== Signature checks after unzipping (ditto keeps extended attributes, unzip drops them)"
for v in release built links; do verify_extracts "$v" "$work/$v.zip"; done

gatekeeper release "$work/release.zip"
gatekeeper links "$work/links.zip"
gatekeeper built "$work/built.zip" click

log ""
log "== Does the signed app still start?"
launch_unquarantined release "$work/release.zip"
launch_unquarantined built "$work/built.zip"
launch_unquarantined links "$work/links.zip"
exit 0
