#!/bin/sh
# Builds Duel Companion without gradle: aapt2 + javac + d8 + apksigner (debug key).
# Usage: companion/build.sh  ->  companion/out/duel-companion.apk
set -eu
HERE=$(cd "$(dirname "$0")" && pwd)
SDK=${ANDROID_HOME:-$HOME/Android/Sdk}
BT=$SDK/build-tools/${BUILD_TOOLS:-36.1.0}
JAR=$SDK/platforms/${PLATFORM:-android-36}/android.jar
OUT=$HERE/out
rm -rf "$OUT"
mkdir -p "$OUT/res" "$OUT/classes" "$OUT/dex"

"$BT/aapt2" compile --dir "$HERE/res" -o "$OUT/res/res.zip"
"$BT/aapt2" link -o "$OUT/unsigned.apk" -I "$JAR" --manifest "$HERE/AndroidManifest.xml" \
    --java "$OUT/gen" "$OUT/res/res.zip"

javac -source 11 -target 11 -nowarn -Xlint:-options -encoding UTF-8 -classpath "$JAR" -d "$OUT/classes" \
    $(find "$HERE/src" "$OUT/gen" -name '*.java')
"$BT/d8" --min-api 29 --lib "$JAR" --output "$OUT/dex" $(find "$OUT/classes" -name '*.class')

cp "$OUT/unsigned.apk" "$OUT/aligned-src.apk"
(cd "$OUT/dex" && zip -q -j "$OUT/aligned-src.apk" classes.dex)
"$BT/zipalign" -f 4 "$OUT/aligned-src.apk" "$OUT/aligned.apk"
"$BT/apksigner" sign --ks "$HOME/.android/debug.keystore" --ks-pass pass:android --key-pass pass:android \
    --out "$OUT/duel-companion.apk" "$OUT/aligned.apk"
echo "$OUT/duel-companion.apk"
