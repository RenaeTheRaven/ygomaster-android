#!/bin/sh
# Builds companion.dex, the bottom-screen Duel Companion that libygomaster.so loads into Master Duel
# (InMemoryDexClassLoader + a Presentation on the second display). No APK, no gradle: javac + d8.
# Usage: companion/build.sh  ->  companion/out/companion.dex
set -eu
HERE=$(cd "$(dirname "$0")" && pwd)
SDK=${ANDROID_HOME:-$HOME/Android/Sdk}
BT=$SDK/build-tools/${BUILD_TOOLS:-36.1.0}
JAR=$SDK/platforms/${PLATFORM:-android-36}/android.jar
OUT=$HERE/out
rm -rf "$OUT"
mkdir -p "$OUT/classes" "$OUT/dex"

javac -source 11 -target 11 -nowarn -Xlint:-options -encoding UTF-8 -classpath "$JAR" -d "$OUT/classes" \
    $(find "$HERE/src" -name '*.java')
"$BT/d8" --release --min-api 29 --lib "$JAR" --output "$OUT/dex" $(find "$OUT/classes" -name '*.class')
mv "$OUT/dex/classes.dex" "$OUT/companion.dex"
echo "$OUT/companion.dex"
