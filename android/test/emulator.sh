#!/usr/bin/env bash
# Drives the app on a running emulator the way a person would. Usage: emulator.sh app-debug.apk output-folder [warning]
# With "warning", a failure is shown as a warning, for a first try that is followed by a second one.
apk=$1; out=$2; level=${3:-error}; id=io.github.rehaan92.afterglow; failed=0
mkdir -p "$out"; exec > >(tee "$out/result.txt") 2>&1
# A failure is also shown on the page of the run, where it can be read without signing in.
explain() { code=$?; [ $code = 0 ] && return; sleep 1; echo "::$level title=Phone test, Android API $api::$(tr -d '\r' < "$out/result.txt" | sed 's/%/%25/g' | awk '{printf "%s%%0A", $0}')"; }
trap explain EXIT
api=$(adb shell getprop ro.build.version.sdk | tr -d '\r'); echo "Android API $api"

check() { if [ "$2" = yes ]; then echo "  ok    $1"; else echo "  FAIL  $1"; failed=1; fi; }
has() { case "$1" in *$2*) echo yes;; *) echo no;; esac; }
shot() { adb exec-out screencap -p > "$out/$1.png"; }
tell() { adb logcat -c; adb shell "am broadcast -n $id/.FakePlayer $1" > /dev/null; sleep 1; adb logcat -d -s FakePlayer:I | tail -n "${2:-1}" | tr -d '\r'; }
# Waits for something to become true, because emulators can be very slow.
until_has() { for _ in 1 2 3 4 5 6 7 8; do r=$(tell "--ez report true"); [ "$(has "$r" "$1")" = yes ] && { echo yes; return; }; done; echo no; }
tap() {
  if [ "$api" -ge 29 ]; then
    for _ in 1 2 3 4 5; do at=$(tell "--es find '$1'" | sed -n 's/.*found \([0-9]* [0-9]*\)$/\1/p'); [ -n "$at" ] && break; done
  else
    adb shell uiautomator dump /sdcard/ui.xml > /dev/null 2>&1
    at=$(adb shell cat /sdcard/ui.xml | tr '>' '\n' | grep -F "\"$1\"" | head -1 | sed -n 's/.*bounds="\[\([0-9]*\),\([0-9]*\)\]\[\([0-9]*\),\([0-9]*\)\]".*/\1 \2 \3 \4/p' | awk 'NF==4 {print int(($1+$3)/2), int(($2+$4)/2)}')
  fi
  if [ -z "$at" ]; then check "find '$1'" no; return; fi
  adb shell input tap $at; sleep 1
}

# The emulator's own home screen sometimes freezes, and Android's message about it would cover the app and catch the taps.
# Freezes of this app are still counted at the end.
adb shell settings put global hide_error_dialogs 1
adb shell settings put secure immersive_mode_confirmations confirmed
adb uninstall $id > /dev/null 2>&1; adb shell settings put system user_rotation 0      # a second try starts like the first
adb install -r "$apk" > /dev/null || exit 1
adb logcat -b crash -c; adb logcat -b events -c
adb shell am start -W -n $id/.MainActivity | grep -E "TotalTime"
sleep 2; shot 1-setup
tap "Try the demo first"; sleep 3; shot 2-demo-player

if [ "$api" -ge 29 ]; then
  tap "Lyrics"; sleep 4; shot 3-demo-lyrics
  sleep 6; shot 4-demo-lyrics-later
  adb shell input keyevent BACK; sleep 1
  check "back leaves the lyrics" "$(has "$(tell "--es find Options")" "found [0-9]")"
  tap "Next song"; sleep 1; tap "Lyrics"; shot 5-no-lyrics
  adb shell input keyevent BACK; sleep 1; adb shell input keyevent BACK; sleep 1

  adb shell cmd notification allow_listener $id/$id.SongAccess; sleep 1
  adb shell am start -n $id/.MainActivity > /dev/null; sleep 2; shot 6-nothing-playing
  began=$(date +%s)
  tell "--es title 'Made Up Song' --es artist 'Nobody At All' --el length 200000 --el at 5000" > /dev/null; sleep 2
  r=$(tell "--ez report true"); echo "  $r"
  check "sees the song another app plays" "$(has "$r" "title=Made Up Song playing=true")"
  check "has its cover" "$(has "$r" "art=true")"
  p=$(echo "$r" | sed -n 's/.*position=\([0-9]*\).*/\1/p'); check "is at the right place in it" "$([ "${p:-0}" -ge 6 ] && [ "$p" -le $((5 + $(date +%s) - began + 1)) ] && echo yes || echo no)"
  shot 7-other-app
  adb logcat -c; tap "Pause"
  check "pause reaches the music app" "$(until_has "playing=false")"
  adb logcat -c; tap "Play"
  check "play reaches the music app" "$(until_has "playing=true")"
  adb shell settings put system accelerometer_rotation 0; adb shell settings put system user_rotation 1; sleep 3; shot 8-landscape
  check "turning the phone keeps the song" "$(until_has "title=Made Up Song playing=true")"
  tap "Lyrics"; sleep 1; shot 9-landscape-lyrics
  adb shell input keyevent BACK; adb shell settings put system user_rotation 0; sleep 3
  tap "Options"; shot 10-options; adb shell input keyevent BACK; sleep 1

  # One real song, to test the lyrics service. Only the number of phrases is printed.
  tell "--es title 'Never Gonna Give You Up' --es artist 'Rick Astley' --el length 213000 --el at 0" > /dev/null; sleep 9
  r=$(tell "--ez report true"); echo "  $r"; check "finds lyrics online" "$(has "$r" "lyrics=FOUND")"

  adb shell dumpsys gfxinfo $id reset > /dev/null; sleep 8
  adb shell dumpsys gfxinfo $id | grep -E "Total frames|Janky frames:|50th|90th"
  adb shell input keyevent HOME; sleep 8; adb shell dumpsys gfxinfo $id reset > /dev/null; sleep 4
  n=$(adb shell dumpsys gfxinfo $id | sed -n 's/.*Total frames rendered: \([0-9]*\).*/\1/p'); check "draws nothing in the background ($n frames)" "$([ "${n:-0}" -le 1 ] && echo yes || echo no)"
fi

adb logcat -b crash -d > "$out/crash.txt"
check "never crashed" "$(grep -q "$id" "$out/crash.txt" && echo no || echo yes)"
check "never stopped responding" "$(adb logcat -b events -d | grep am_anr | grep -q "$id" && echo no || echo yes)"
[ $failed = 0 ] && echo "ALL OK" || echo "SOME FAILED"
exit $failed
