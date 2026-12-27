#!/usr/bin/env bash
# Builds Afterglow.app for every Mac (Apple chips and Intel) and packs it: mac/out/Afterglow-Mac.zip. Needs Xcode's tools.
set -euo pipefail
cd "$(dirname "$0")"
swift build -c release --arch arm64 --arch x86_64
bin=$(swift build -c release --arch arm64 --arch x86_64 --show-bin-path)
rm -rf out; app=out/Afterglow.app; mkdir -p $app/Contents/MacOS $app/Contents/Resources out/Afterglow.iconset
cp "$bin/Afterglow" $app/Contents/MacOS/
cp Info.plist $app/Contents/
cp moon.jpg ../src/Afterglow/Assets/emojis.json ../LICENSE $app/Contents/Resources/
# The pictures of space, not larger than the screen can show
mkdir -p $app/Contents/Resources/sky; sky=../src/Afterglow/Assets/sky; cp $sky/CREDITS.txt $sky/thumb-*.jpg $sky/ring.png $app/Contents/Resources/sky/
for p in $sky/*.jpg; do n=$(basename "$p"); case $n in thumb-*) ;; *)
    # sips would also make small pictures larger
    if [ "$(sips -g pixelWidth "$p" | awk "/pixelWidth/ {print \$2}")" -gt 4096 ]; then sips -s format jpeg -s formatOptions 82 --resampleHeightWidthMax 4096 "$p" --out $app/Contents/Resources/sky/$n >/dev/null; else cp "$p" $app/Contents/Resources/sky/$n; fi;; esac; done
"$bin/Checks" icon out/Afterglow.iconset
iconutil -c icns out/Afterglow.iconset -o $app/Contents/Resources/Afterglow.icns
# Signed for this Mac only: a certificate that every Mac trusts costs 99 dollars a year. README.md explains how to open the app.
codesign --force --sign - $app
codesign --verify --strict $app
ditto -c -k --keepParent $app out/Afterglow-Mac.zip
cp "$bin/Checks" out/
lipo -archs $app/Contents/MacOS/Afterglow
ls -l out/Afterglow-Mac.zip
