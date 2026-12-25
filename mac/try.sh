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
check "still running" "$(kill -0 "$pid" 2>/dev/null && echo yes || echo no)"
kill "$pid" 2>/dev/null; sleep 1
open -n mac/out/Afterglow.app --args --demo --paused
sleep 7; shot cover; pkill -x Afterglow; sleep 1

# The welcome message of a first start
open -n mac/out/Afterglow.app; sleep 4; shot welcome; pkill -x Afterglow
check "no crash report" "$(ls ~/Library/Logs/DiagnosticReports/Afterglow* 2>/dev/null | grep -q . && echo no || echo yes)"

# The half of the app for Intel Macs, through Rosetta
if arch -x86_64 /usr/bin/true 2>/dev/null; then check "the Intel version passes the same checks" "$(arch -x86_64 mac/out/Checks src/Afterglow/Assets/emojis.json | grep -q " 0 failed" && echo yes || echo no)"
else echo "       (no Rosetta here, so the Intel version was only built)"; fi

# The real Music app with a spoken sound file. If Music won't play it here, that is only noted.
say -o "$TMPDIR/Afterglow test.aiff" "This is a longer sentence, spoken by the computer, so that the music app has something to play for a while. It goes on, and on, and on, until the test is over."
perl -e 'alarm 40; exec @ARGV' osascript -e "tell application \"Music\" to play (add (POSIX file \"$TMPDIR/Afterglow test.aiff\"))" 2>&1 | head -2
sleep 1; shot music
if [ "$(perl -e 'alarm 10; exec @ARGV' osascript -e 'tell application "Music" to player state as text' 2>/dev/null)" = playing ]; then perl -e 'alarm 30; exec @ARGV' mac/out/Checks music || failed=1
else echo "       (Music did not play here, so it was not tried)"; fi
exit $failed
