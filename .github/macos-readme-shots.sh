#!/bin/bash
# TEMPORARY (not for beta/master): walk through opening the signed macOS build after a browser download,
# taking a screenshot at each step for the README.
# Usage: macos-readme-shots.sh <signed zip>
set -uo pipefail

zip="$1"
app_name=AFMDataClient_MacOS
report="$RUNNER_TEMP/report"
work="$RUNNER_TEMP/work"
mkdir -p "$report" "$work"
summary="$report/summary.txt"

log() { echo "$*" | tee -a "$summary"; }
limit() { local secs="$1"; shift; perl -e 'alarm shift; exec @ARGV' "$secs" "$@"; }
oneline() { tr '\n' ' ' | cut -c1-"${1:-900}"; }
shot() { screencapture -x "$report/$1.png"; log "screenshot $1"; }

# Mouse helper: move+scroll or click at screen points (points, not pixels).
cat > "$work/mouse.swift" <<'SWIFT'
import CoreGraphics
import Foundation
let a = CommandLine.arguments
let p = CGPoint(x: Double(a[2])!, y: Double(a[3])!)
CGEvent(mouseEventSource: nil, mouseType: .mouseMoved, mouseCursorPosition: p, mouseButton: .left)!.post(tap: .cghidEventTap)
usleep(300_000)
if a[1] == "scroll" {
    let steps = Int(a[4])!
    for _ in 0..<abs(steps) {
        CGEvent(scrollWheelEvent2Source: nil, units: .line, wheelCount: 1, wheel1: Int32(steps < 0 ? -3 : 3), wheel2: 0, wheel3: 0)!.post(tap: .cghidEventTap)
        usleep(60_000)
    }
} else if a[1] == "click" {
    CGEvent(mouseEventSource: nil, mouseType: .leftMouseDown, mouseCursorPosition: p, mouseButton: .left)!.post(tap: .cghidEventTap)
    usleep(120_000)
    CGEvent(mouseEventSource: nil, mouseType: .leftMouseUp, mouseCursorPosition: p, mouseButton: .left)!.post(tap: .cghidEventTap)
}
SWIFT
swiftc -O -o "$work/mouse" "$work/mouse.swift" 2>&1 | tail -3
mouse() { limit 30 "$work/mouse" "$@"; }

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
				set wpos to ""
				try
					set {wx, wy} to position of w
					set {ww, wh} to size of w
					set wpos to " at " & ((wx as integer) as text) & ", " & ((wy as integer) as text) & " size " & ((ww as integer) as text) & ", " & ((wh as integer) as text)
				end try
				set out to out & "window: " & wn & wpos & linefeed
				try
					set els to entire contents of w
				on error
					set els to {}
				end try
				repeat with e in els
					try
						set r to role of e
						if r is in {"AXStaticText", "AXButton", "AXHeading", "AXTextField", "AXSecureTextField", "AXSheet"} then
							set n to ""
							set v to ""
							set d to ""
							set pos to ""
							try
								set n to name of e as text
							end try
							try
								set v to value of e as text
							end try
							try
								set d to description of e as text
							end try
							try
								set {ex, ey} to position of e
								set {ew, eh} to size of e
								set pos to ((ex as integer) as text) & "," & ((ey as integer) as text) & " " & ((ew as integer) as text) & "x" & ((eh as integer) as text)
							end try
							set out to out & r & " | " & n & " | " & v & " | " & d & " | " & pos & linefeed
						end if
					end try
				end repeat
			end repeat
		end tell
	end tell
	return out
end run
OSA

# Print "x y w h" of the first element in a process whose name, value or description contains the text.
cat > "$work/find.applescript" <<'OSA'
on run argv
	set procName to item 1 of argv
	set wanted to item 2 of argv
	set wantedRole to item 3 of argv
	tell application "System Events"
		if not (exists process procName) then return "none"
		tell process procName
			repeat with w in windows
				try
					set els to entire contents of w
				on error
					set els to {}
				end try
				repeat with e in els
					try
						if (role of e as text) is wantedRole then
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
							if n contains wanted or v contains wanted or d contains wanted then
								set {px, py} to position of e
								set {sx, sy} to size of e
								return ((px as integer) as text) & " " & ((py as integer) as text) & " " & ((sx as integer) as text) & " " & ((sy as integer) as text)
							end if
						end if
					end try
				end repeat
			end repeat
		end tell
	end tell
	return "none"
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

find_el() { limit 180 osascript "$work/find.applescript" "$@" 2>&1; }
click_center() { # x y w h
  local cx=$(( $1 + $3 / 2 )) cy=$(( $2 + $4 / 2 ))
  mouse click "$cx" "$cy"
  log "clicked at $cx,$cy"
}

log "== Runner"
sw_vers | tee -a "$summary"
log "machine: $(uname -m)"
log "Gatekeeper: $(spctl --status 2>&1)"

# Try a sharper (HiDPI) display mode for the screenshots.
if brew install displayplacer > "$report/displayplacer-install.txt" 2>&1; then
  displayplacer list > "$report/displays.txt" 2>&1
  id=$(grep -m1 "Persistent screen id" "$report/displays.txt" | awk '{print $4}')
  mode=$(grep -E "mode [0-9]+: res:[0-9]+x[0-9]+ .*scaling:on" "$report/displays.txt" |
    awk '{split($3,r,":"); split(r[2],wh,"x"); if (wh[1] >= 1000 && wh[1] <= 1440) print $2}' | head -1 | tr -d ':')
  log "display id $id, HiDPI mode: ${mode:-none}"
  if [[ -n "$id" && -n "$mode" ]]; then
    displayplacer "id:$id mode:$mode" >> "$report/displays.txt" 2>&1
    sleep 5
  fi
else
  log "displayplacer not installed"
fi
system_profiler SPDisplaysDataType 2>/dev/null | grep -E "Resolution|UI Looks like|Retina" | tee -a "$summary"

# Download-like copy: quarantined zip unpacked by Archive Utility (what Safari and a double-click use).
dl="$HOME/Downloads"
cp "$zip" "$dl/$app_name.zip"
xattr -w com.apple.quarantine "0083;$(printf %x "$(date +%s)");Safari;$(uuidgen)" "$dl/$app_name.zip"
open -g -a "Archive Utility" "$dl/$app_name.zip"
for _ in $(seq 1 60); do
  [[ -f "$dl/$app_name.app/Contents/Info.plist" ]] && break
  sleep 2
done
sleep 5
killall "Archive Utility" 2>/dev/null
# Move to Applications like a player would (Finder keeps the quarantine flag).
ditto "$dl/$app_name.app" "/Applications/$app_name.app"
rm -rf "$dl/$app_name.app"
app="/Applications/$app_name.app"
log "quarantine: $(xattr -p com.apple.quarantine "$app" 2>&1)"
codesign --verify --deep --strict "$app" 2>&1 | tee -a "$summary"
osascript -e 'tell application "Finder" to close every window' 2>/dev/null

log ""
log "== Step 1: open the app"
(limit 600 open "$app" > "$report/open.txt" 2>&1; echo "open rc=$?" >> "$report/open.txt") &
sleep 15
shot 1-not-opened
limit 180 osascript "$work/dump.applescript" CoreServicesUIAgent > "$report/1-not-opened.txt" 2>&1
log "dialog: $(oneline < "$report/1-not-opened.txt")"
done_btn=$(find_el CoreServicesUIAgent Done AXButton)
log "Done button: $done_btn"
[[ "$done_btn" != none ]] && click_center $done_btn
sleep 3

log ""
log "== Step 2: Privacy & Security"
open "x-apple.systempreferences:com.apple.settings.PrivacySecurity.extension"
sleep 12
limit 180 osascript "$work/dump.applescript" "System Settings" > "$report/2-settings-top.txt" 2>&1
win=$(head -1 "$report/2-settings-top.txt")
log "settings window: $win"
read -r wx wy ww wh < <(echo "$win" | sed -E 's/.* at ([0-9-]+), ([0-9-]+) size ([0-9]+), ([0-9]+).*/\1 \2 \3 \4/')
px=$(( wx + ww * 2 / 3 )); py=$(( wy + wh / 2 ))
for i in $(seq 1 12); do
  notice=$(find_el "System Settings" "was blocked" AXStaticText)
  if [[ "$notice" != none ]]; then
    read -r nx ny nw nh <<< "$notice"
    if (( ny > wy + 80 && ny + 60 < wy + wh )); then break; fi
  fi
  mouse scroll "$px" "$py" -8
  sleep 1
done
log "blocked notice at: $notice"
# Bring the notice to the middle of the pane if it is near the bottom.
if [[ "$notice" != none ]]; then
  read -r nx ny nw nh <<< "$notice"
  if (( ny > wy + wh * 2 / 3 )); then mouse scroll "$px" "$py" -3; sleep 1; fi
fi
shot 2-privacy-security
limit 180 osascript "$work/dump.applescript" "System Settings" > "$report/2-settings.txt" 2>&1
log "settings text: $(grep -i -E 'blocked|could not verify|Open Anyway' "$report/2-settings.txt" | oneline)"

log ""
log "== Step 3: Open Anyway"
btn=$(find_el "System Settings" "Open Anyway" AXButton)
[[ "$btn" == none ]] && btn=$(find_el "System Settings" "was blocked" AXButton)
log "Open Anyway button: $btn"
if [[ "$btn" != none ]]; then
  click_center $btn
  sleep 8
  shot 3-after-open-anyway
  log "windows: $(limit 60 osascript "$work/windows.applescript" 2>&1 | oneline)"
  for p in CoreServicesUIAgent SecurityAgent "System Settings"; do
    limit 180 osascript "$work/dump.applescript" "$p" > "$report/3-$p.txt" 2>&1
    log "$p: $(grep -v -E '^AXStaticText \| (Wi|Bluetooth|Network|Energy|General|Accessibility|Appearance|Desktop|Displays|Menu|Siri|Spotlight|Wallpaper|Notifications|Sound|Focus|Screen Time)' "$report/3-$p.txt" | oneline 1500)"
  done
  # A second prompt can ask to confirm with another Open Anyway button.
  second=$(find_el CoreServicesUIAgent "Open Anyway" AXButton)
  log "second Open Anyway: $second"
  if [[ "$second" != none ]]; then
    click_center $second
    sleep 8
    shot 4-after-second-open-anyway
    log "windows: $(limit 60 osascript "$work/windows.applescript" 2>&1 | oneline)"
    for p in SecurityAgent CoreServicesUIAgent "System Settings"; do
      limit 180 osascript "$work/dump.applescript" "$p" > "$report/4-$p.txt" 2>&1
      log "$p: $(grep -v -E '^AXStaticText \| (Wi|Bluetooth|Network|Energy|General|Accessibility|Appearance|Desktop|Displays|Menu|Siri|Spotlight|Wallpaper|Notifications|Sound|Focus|Screen Time)' "$report/4-$p.txt" | oneline 1500)"
    done
  fi
fi
log "app running: $(pgrep -fl "$app_name.app/Contents/MacOS" | oneline)"
cat "$report/open.txt" >> "$summary" 2>/dev/null
exit 0
