#!/bin/bash
# TEMPORARY test (not for beta/master): what macOS Gatekeeper does with each macOS build after it is
# downloaded from the web, with screenshots of each prompt. Compares the current release zip with a zip
# signed by scripts/sign-macos-app.sh.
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
oneline() { tr '\n' ' ' | cut -c1-"${1:-700}"; }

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
						if r is in {"AXStaticText", "AXButton", "AXHeading", "AXTextArea", "AXTextField", "AXSecureTextField"} then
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

# Click the first button in a process's windows whose name or description matches.
cat > "$work/click.applescript" <<'OSA'
on run argv
	set procName to item 1 of argv
	set wanted to item 2 of argv
	tell application "System Events"
		if not (exists process procName) then return "no process " & procName
		tell process procName
			repeat with w in windows
				try
					set els to entire contents of w
				on error
					set els to {}
				end try
				repeat with e in els
					try
						if role of e is "AXButton" then
							set n to ""
							try
								set n to name of e as text
							end try
							set d to ""
							try
								set d to description of e as text
							end try
							if n contains wanted or d contains wanted then
								click e
								return "clicked " & n & " / " & d
							end if
						end if
					end try
				end repeat
			end repeat
		end tell
	end tell
	return "no button matching " & wanted
end run
OSA

# In Privacy & Security, scroll to the blocked-app notice; with "click", press its button (Open Anyway).
cat > "$work/blocked.applescript" <<'OSA'
on run argv
	set doClick to (count of argv) > 0
	tell application "System Events"
		tell process "System Settings"
			repeat with e in (entire contents of window 1)
				try
					if role of e is "AXButton" and (name of e as text) contains "was blocked" then
						try
							perform action "AXScrollToVisible" of e
						end try
						set t to ""
						try
							set t to title of e as text
						end try
						set h to ""
						try
							set h to help of e as text
						end try
						set a to ""
						try
							set a to (value of attribute "AXTitle" of e) as text
						end try
						if doClick then
							click e
							return "clicked the button next to the blocked notice (title=" & t & ", AXTitle=" & a & ", help=" & h & ")"
						end if
						return "found the button next to the blocked notice (title=" & t & ", AXTitle=" & a & ", help=" & h & ")"
					end if
				end try
			end repeat
		end tell
	end tell
	return "no blocked notice"
end run
OSA

shot() { screencapture -x "$report/$1.png"; }

log "== Runner"
sw_vers | tee -a "$summary"
log "machine: $(uname -m), testing the $arch zip"
system_profiler SPDisplaysDataType 2>/dev/null | grep -E "Resolution|UI Looks like|Retina" | tee -a "$summary"
log "Gatekeeper: $(spctl --status 2>&1)"
if ! spctl --status 2>&1 | grep -q "enabled"; then
  sudo spctl --global-enable 2>&1 || sudo spctl --master-enable 2>&1
  log "Gatekeeper after enabling: $(spctl --status 2>&1)"
fi

curl -sSL -o "$work/release.zip" \
  "https://github.com/JPCodeCraft/AlbionDataAvalonia/releases/download/$release_tag/${app_name}_$arch.app.zip"
cp "$built_zip" "$work/built.zip"

log ""
log "== Signature checks after unzipping (ditto and Archive Utility keep extended attributes, unzip drops them)"
for v in release built; do
  for tool in ditto unzip; do
    d="$work/x-$v-$tool"
    mkdir -p "$d"
    if [[ "$tool" == ditto ]]; then ditto -x -k "$work/$v.zip" "$d"; else unzip -q "$work/$v.zip" -d "$d"; fi
    codesign --verify --deep --strict --verbose=2 "$d/$app_name.app" > "$report/$v-verify-$tool.txt" 2>&1
    log "[$v] codesign verify after $tool: rc=$? $(tail -2 "$report/$v-verify-$tool.txt" | oneline 300)"
  done
done
log "[built] layout of Contents/MacOS: $(ls -l "$work/x-built-unzip/$app_name.app/Contents/MacOS" | awk 'NR>1 {print $1, $9, $10, $11}' | oneline 900)"

# Download-like copy: quarantined zip unpacked by Archive Utility (what Safari and a double-click use).
unpack() {
  local variant="$1"
  local dl="$HOME/Downloads/gk-$variant"
  mkdir -p "$dl"
  cp "$work/$variant.zip" "$dl/$app_name.zip"
  xattr -w com.apple.quarantine "0083;$(printf %x "$(date +%s)");Safari;$(uuidgen)" "$dl/$app_name.zip"
  open -g -a "Archive Utility" "$dl/$app_name.zip"
  for _ in $(seq 1 60); do
    [[ -f "$dl/$app_name.app/Contents/Info.plist" ]] && break
    sleep 2
  done
  sleep 5
  killall "Archive Utility" 2>/dev/null
  echo "$dl/$app_name.app"
}

blocked_launch() {
  local variant="$1" app="$2"
  log ""
  log "== $variant (downloaded copy)"
  log "[$variant] quarantine: $(xattr -p com.apple.quarantine "$app" 2>&1)"
  codesign -dvv "$app" > "$report/$variant-codesign-info.txt" 2>&1
  log "[$variant] signature: $(grep -E '^(Signature|Info.plist|Sealed Resources)' "$report/$variant-codesign-info.txt" | oneline)"
  codesign --verify --deep --strict --verbose=2 "$app" > "$report/$variant-verify.txt" 2>&1
  log "[$variant] codesign verify: rc=$? $(tail -2 "$report/$variant-verify.txt" | oneline 300)"
  spctl -a -vvv -t exec "$app" > "$report/$variant-spctl.txt" 2>&1
  log "[$variant] spctl: $(oneline < "$report/$variant-spctl.txt")"
  # open waits until the Gatekeeper prompt is answered, so it runs in the background.
  (limit 300 open "$app" > "$report/$variant-open.txt" 2>&1; echo "open rc=$?" >> "$report/$variant-open.txt") &
  sleep 15
  shot "$variant-1-first-open"
  limit 180 osascript "$work/dump.applescript" CoreServicesUIAgent > "$report/$variant-1-first-open.txt" 2>&1
  log "[$variant] first open: $(oneline < "$report/$variant-1-first-open.txt")"
}

log ""
log "== Current release"
release_app=$(unpack release)
blocked_launch release "$release_app"
log "[release] dismiss: $(limit 120 osascript "$work/click.applescript" CoreServicesUIAgent Cancel 2>&1)"
sleep 3
open "x-apple.systempreferences:com.apple.settings.PrivacySecurity.extension"
sleep 10
log "[release] Privacy & Security: $(limit 180 osascript "$work/blocked.applescript" 2>&1)"
sleep 2
shot "release-2-privacy-security"
limit 30 osascript -e 'quit app "System Settings"' 2>/dev/null
killall "System Settings" 2>/dev/null
sleep 3

log ""
log "== Signed build"
built_app=$(unpack built)
blocked_launch built "$built_app"
log "[built] press Done: $(limit 120 osascript "$work/click.applescript" CoreServicesUIAgent Done 2>&1)"
sleep 3
open "x-apple.systempreferences:com.apple.settings.PrivacySecurity.extension"
sleep 10
log "[built] Privacy & Security: $(limit 180 osascript "$work/blocked.applescript" 2>&1)"
sleep 3
shot "built-2-privacy-security"
limit 180 osascript "$work/dump.applescript" "System Settings" > "$report/built-2-privacy-security.txt" 2>&1
log "[built] $(limit 180 osascript "$work/blocked.applescript" click 2>&1)"
sleep 10
shot "built-3-after-open-anyway"
log "[built] windows after Open Anyway: $(limit 60 osascript "$work/windows.applescript" 2>&1 | oneline)"
for p in CoreServicesUIAgent SecurityAgent "System Settings"; do
  limit 180 osascript "$work/dump.applescript" "$p" > "$report/built-3-$p.txt" 2>&1
  log "[built] $p after Open Anyway: $(oneline 900 < "$report/built-3-$p.txt")"
done
# If macOS asks once more, answer Open Anyway and capture what follows (usually a password prompt).
log "[built] second prompt: $(limit 120 osascript "$work/click.applescript" CoreServicesUIAgent "Open Anyway" 2>&1)"
sleep 8
shot "built-4-after-second-open-anyway"
log "[built] windows now: $(limit 60 osascript "$work/windows.applescript" 2>&1 | oneline)"
for p in CoreServicesUIAgent SecurityAgent; do
  limit 180 osascript "$work/dump.applescript" "$p" > "$report/built-4-$p.txt" 2>&1
  log "[built] $p: $(oneline 900 < "$report/built-4-$p.txt")"
done
log "[built] app running: $(pgrep -fl "$app_name.app/Contents/MacOS" | oneline)"
cat "$report/built-open.txt" >> "$summary" 2>/dev/null
pkill -f "$app_name.app/Contents/MacOS" 2>/dev/null
killall SecurityAgent 2>/dev/null
limit 30 osascript -e 'quit app "System Settings"' 2>/dev/null
killall "System Settings" 2>/dev/null
sleep 3

log ""
log "== Does the signed app start? (quarantine removed, as after Open Anyway)"
for v in release built; do
  d="$work/run-$v"
  mkdir -p "$d"
  ditto -x -k "$work/$v.zip" "$d"
  xattr -dr com.apple.quarantine "$d/$app_name.app" 2>/dev/null
  data="$HOME/Library/Application Support/AFMDataClient"
  rm -rf "$data"
  (limit 60 open "$d/$app_name.app" > "$report/$v-run-open.txt" 2>&1) &
  sleep 30
  shot "$v-5-running"
  log "[$v] app process after 30 s: $(pgrep -f "$d/$app_name.app/Contents/MacOS" | oneline)"
  log "[$v] app data: $(cd "$data" 2>/dev/null && find . -maxdepth 2 | oneline)"
  latest=$(ls -t "$data/logs/"* 2>/dev/null | head -1)
  [[ -n "$latest" ]] && cp "$latest" "$report/$v-app-log.txt"
  log "[$v] app log lines with error/exception (capture permission warnings expected): $(grep -i -E 'error|exception|fatal' "$report/$v-app-log.txt" 2>/dev/null | grep -v -c PermissionDenied)"
  pkill -f "$d/$app_name.app/Contents/MacOS" 2>/dev/null
  sleep 3
done
exit 0
