#!/usr/bin/env bash
# Opens the finished app on GitHub's Mac, plays the demo and takes pictures of the screen. Usage: try.sh output-folder
out=$1; mkdir -p "$out"; failed=0
check() { if [ "$2" = yes ]; then echo "  ok   $1"; else echo " FAIL  $1"; failed=1; fi; }
open -n mac/out/Afterglow.app --args --demo
sleep 5; pid=$(pgrep -x Afterglow | head -1)
check "opens" "$([ -n "$pid" ] && echo yes || echo no)"
n=0; for wait in 1 3 4 6 5; do sleep $wait; n=$((n + 1)); screencapture -x "$out/$n.png" || true; done
[ -n "$pid" ] && ps -o %cpu=,rss= -p "$pid" | awk '{printf "       CPU %s%% of one core, memory %d MB\n", $1, $2 / 1024}'
[ -n "$pid" ] && top -l 3 -s 2 -pid "$pid" -stats pid,cpu,mem | tail -1 | awk '{print "       over two seconds: CPU " $2 "%, memory " $3}'
check "still running after 25 seconds" "$(kill -0 "$pid" 2>/dev/null && echo yes || echo no)"
check "no crash report" "$(ls ~/Library/Logs/DiagnosticReports/Afterglow* 2>/dev/null | grep -q . && echo no || echo yes)"
kill "$pid" 2>/dev/null
exit $failed
