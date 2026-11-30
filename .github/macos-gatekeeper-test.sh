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
tell application "System Events"
	tell process "System Settings"
		repeat with e in (entire contents of window 1)
			try
				if role of e is "AXButton" and (name of e as text) contains "Open Anyway" then
					try
						perform action "AXScrollToVisible" of e
					end try
					return "found Open Anyway button"
				end if
			end try
		end repeat
	end tell
end tell
return "no Open Anyway button in the accessibility tree"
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

# Comparison variant: the release app re-signed with codesign --deep.
mkdir -p "$work/deep"
ditto -x -k "$work/release.zip" "$work/deep"
codesign --force --deep --sign - "$work/deep/$app_name.app" > "$report/deep-sign.txt" 2>&1
log "deep: codesign --deep sign rc=$?"
(cd "$work/deep" && ditto -c -k --sequesterRsrc --keepParent "$app_name.app" "$work/deep.zip")

# Comparison variant: only the native libraries signed, then the bundle (no signatures on data files).
mkdir -p "$work/macho"
ditto -x -k "$work/release.zip" "$work/macho"
for f in "$work/macho/$app_name.app/Contents/MacOS/"*.dylib; do codesign --force --sign - "$f" >> "$report/macho-sign.txt" 2>&1; done
codesign --force --sign - "$work/macho/$app_name.app" >> "$report/macho-sign.txt" 2>&1
log "macho-only: bundle sign rc=$? ($(tail -1 "$report/macho-sign.txt"))"
(cd "$work/macho" && ditto -c -k --sequesterRsrc --keepParent "$app_name.app" "$work/macho.zip")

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
  local variant="$1" zip="$2"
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
  open "$app" > "$report/$variant-open.txt" 2>&1
  log "[$variant] open rc=$? $(cat "$report/$variant-open.txt")"
  sleep 12
  screencapture -x "$report/$variant-1-dialog.png"
  log "[$variant] windows: $(osascript "$work/windows.applescript" 2>&1 | tr '\n' ' ')"
  osascript "$work/dump.applescript" CoreServicesUIAgent > "$report/$variant-dialog.txt" 2>&1
  log "[$variant] dialog: $(tr '\n' ' ' < "$report/$variant-dialog.txt")"
  log "[$variant] app running: $(pgrep -f "$app_name.app/Contents/MacOS" | tr '\n' ' ' || true)"
  log show --start "$start" --style compact \
    --predicate 'process == "syspolicyd" OR process == "CoreServicesUIAgent" OR process == "XprotectService"' \
    > "$report/$variant-log.txt" 2>&1
  log "[$variant] dismiss: $(osascript "$work/click.applescript" CoreServicesUIAgent 2>&1)"
  pkill -f "$app_name.app/Contents/MacOS" 2>/dev/null
  sleep 3

  open "x-apple.systempreferences:com.apple.settings.PrivacySecurity.extension"
  sleep 10
  log "[$variant] settings: $(osascript "$work/open-anyway.applescript" 2>&1)"
  sleep 2
  osascript "$work/dump.applescript" "System Settings" > "$report/$variant-settings.txt" 2>&1
  log "[$variant] settings text about the app: $(grep -i -E 'open anyway|blocked|AFMDataClient|damaged' "$report/$variant-settings.txt" | tr '\n' ' ')"
  screencapture -x "$report/$variant-2-settings.png"
  osascript -e 'quit app "System Settings"' 2>/dev/null
  killall "System Settings" 2>/dev/null
  sleep 3
}

launch_unquarantined() {
  local variant="$1" zip="$2"
  local d="$work/run-$variant"
  mkdir -p "$d"
  ditto -x -k "$zip" "$d"
  xattr -dr com.apple.quarantine "$d/$app_name.app" 2>/dev/null
  open "$d/$app_name.app"
  sleep 25
  screencapture -x "$report/$variant-3-running.png"
  log "[$variant] without quarantine, app process after 25 s: $(pgrep -f "$d/$app_name.app/Contents/MacOS" | tr '\n' ' ' || true)"
  pkill -f "$d/$app_name.app/Contents/MacOS" 2>/dev/null
  sleep 3
}

log ""
log "== Signature checks after unzipping (ditto keeps extended attributes, unzip drops them)"
for v in release built deep macho; do verify_extracts "$v" "$work/$v.zip"; done

for v in release built deep macho; do gatekeeper "$v" "$work/$v.zip"; done

log ""
log "== Does the signed app still start?"
launch_unquarantined release "$work/release.zip"
launch_unquarantined built "$work/built.zip"
exit 0
