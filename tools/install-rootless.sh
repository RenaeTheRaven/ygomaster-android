#!/bin/sh
# Build the side-by-side app from local game APKs, then install it over ADB.
set -eu
[ "$#" -eq 3 ] || {
    echo "Usage: sh install-rootless.sh STOCK_APK_DIRECTORY ANDROID_BUILD_TOOLS DEVICE_SERIAL" >&2
    exit 2
}
HERE=$(cd "$(dirname "$0")" && pwd)
if [ -d "$HERE/runtime" ]; then
    KIT=$HERE
else
    KIT=$HERE/../out/installers/rootless-kit
fi
STOCK=$(cd "$1" && pwd)
BUILD_TOOLS=$(cd "$2" && pwd)
SDK=$(cd "$BUILD_TOOLS/../.." && pwd)
ADB=$SDK/platform-tools/adb
SERIAL=$3
OUTPUT=$KIT/out/local-apks
KEYSTORE=${YGOMASTER_KEYSTORE:-$KIT/out/rootless-debug.keystore}
if [ -z "${YGOMASTER_KEYSTORE:-}" ] && [ ! -f "$KEYSTORE" ] && [ -f "$HOME/.android/debug.keystore" ]; then
    KEYSTORE=$HOME/.android/debug.keystore
fi

echo "Provide your own Master Duel 2.9.0 ARM64 splits and matching downloaded cache."
echo "No Master Duel APKs, artwork, or downloaded game assets are included in this kit."
mkdir -p "$KIT/out"
if [ ! -f "$KEYSTORE" ]; then
    umask 077
    keytool -genkeypair -keystore "$KEYSTORE" -storepass android -keypass android \
        -alias androiddebugkey -keyalg RSA -keysize 2048 -validity 10000 \
        -dname "CN=Android Debug,O=Android,C=US"
fi
python3 "$KIT/tools/build-rootless-test.py" --build-tools "$BUILD_TOOLS" \
    --keystore "$KEYSTORE" --stock-apks "$STOCK" --runtime "$KIT/runtime" --output "$OUTPUT"
"$ADB" -s "$SERIAL" install-multiple -r "$OUTPUT/base.apk" \
    "$OUTPUT/split_UnityDataAssetPack.apk" "$OUTPUT/split_config.arm64_v8a.apk"
echo "Open the side-by-side app and select Import asset cache. Use your matching 2.9.0 .tar archive."
