#!/usr/bin/env bash
# Opens the finished app on GitHub's Mac, plays the demo and takes pictures of the screen. Usage: try.sh output-folder
out=$1; mkdir -p "$out"; failed=0
check() { if [ "$2" = yes ]; then echo "  ok   $1"; else echo " FAIL  $1"; failed=1; fi; }
shot() { screencapture -x "$out/$1.png" || true; }
open -n mac/out/Afterglow.app --args --demo
sleep 3; pid=$(pgrep -x Afterglow | head -1)
check "opens" "$([ -n "$pid" ] && echo yes || echo no)"
[ -n "$pid" ] || exit 1
shot buttons
for n in 1 2 3; do sleep 4; shot "lyrics-$n"; done
seconds() { ps -o time= -p "$pid" | awk -F: '{print $1 * 60 + $2}'; }
a=$(seconds); sleep 5; b=$(seconds)
awk -v a="$a" -v b="$b" 'BEGIN { printf "       CPU over five seconds: %.0f%% of one core\n", (b - a) * 20 }'
footprint "$pid" 2>/dev/null | grep -iE "footprint:|phys_footprint" | head -2
sample "$pid" 2 -file "$out/sample.txt" >/dev/null 2>&1
awk -v a="$a" -v b="$b" 'BEGIN { exit (b - a) * 20 > 60 }' && check "it is easy on the processor" yes || check "it is easy on the processor" no
check "still running" "$(kill -0 "$pid" 2>/dev/null && echo yes || echo no)"
kill "$pid" 2>/dev/null; sleep 1
open -n mac/out/Afterglow.app --args --demo --paused
sleep 7; shot cover; pkill -x Afterglow; sleep 1

# The lyrics over a planet, the Edit panel, and another style
open -n mac/out/Afterglow.app --args --demo --space; sleep 11; shot app-space; pkill -x Afterglow; sleep 1
open -n mac/out/Afterglow.app --args --demo --match; sleep 11; shot app-match; pkill -x Afterglow; sleep 1
open -n mac/out/Afterglow.app --args --demo --edit; sleep 7; shot app-edit; pkill -x Afterglow; sleep 1
open -n mac/out/Afterglow.app --args --demo --style=poster --player; sleep 8; shot app-poster; pkill -x Afterglow; sleep 1

# The Songs window before Spotify is connected, and with a pretend Spotify
open -n mac/out/Afterglow.app --args --demo --songs; sleep 4; shot songs-setup; pkill -x Afterglow; sleep 1
mac/out/Checks pictures "$out" || check "takes pictures of the songs" no

# The welcome message of a first start
open -n mac/out/Afterglow.app; sleep 4; shot welcome; pkill -x Afterglow
check "no crash report" "$(ls ~/Library/Logs/DiagnosticReports/Afterglow* 2>/dev/null | grep -q . && echo no || echo yes)"

# The half of the app for Intel Macs, through Rosetta
if arch -x86_64 /usr/bin/true 2>/dev/null; then
    arch -x86_64 mac/out/Checks src/Afterglow/Assets/emojis.json > intel.txt 2>&1; grep -E "FAIL|passed," intel.txt
    check "the Intel version passes the same checks" "$(grep -q " 0 failed" intel.txt && echo yes || echo no)"
else echo "       (no Rosetta here, so the Intel version was only built)"; fi

# Following the real sound: nobody can answer the question of macOS here, so this only tells what happens
mac/out/Checks sound &
listening=$!; for n in 1 2 3 4; do afplay /System/Library/Sounds/Submarine.aiff 2>/dev/null || sleep 1; done; sleep 2; shot sound; kill $listening 2>/dev/null

# Not tried here: the real Spotify and Music apps, because macOS wants a person to allow that.
exit $failed
