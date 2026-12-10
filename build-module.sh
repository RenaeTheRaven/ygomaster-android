#!/bin/sh
# Assemble the Magisk module zip (native side) and the managed folder for /sdcard.
set -e
"$(dirname "$0")/tools/apply-patches.sh"
ROOT=$(cd "$(dirname "$0")" && pwd)
OUT=$ROOT/out; STAGE=$OUT/module
MONO=$ROOT/third_party/mono-android-arm64-10.0.16/pack/runtimes/android-arm64
rm -rf "$STAGE" && mkdir -p "$STAGE/zygisk" "$STAGE/lib"
cp -r "$ROOT/magisk/." "$STAGE/"
cp "$ROOT/native/build/libygomaster_zygisk.so" "$STAGE/zygisk/arm64-v8a.so"
cp "$ROOT/native/build/libygomaster.so" "$ROOT/third_party/shadowhook-2.0.1/aar/prefab/modules/shadowhook/libs/android.arm64-v8a/libshadowhook.so" "$STAGE/lib/"
mkdir -p "$STAGE/system/lib64" && cp "$ROOT/third_party/shadowhook-2.0.1/aar/jni/arm64-v8a/libshadowhook_nothing.so" "$STAGE/system/lib64/"  # ShadowHook dlopens it by name
for l in libmonosgen-2.0.so libmono-component-marshal-ilgen.so libSystem.Native.so libSystem.Globalization.Native.so libSystem.IO.Compression.Native.so; do cp "$MONO/native/$l" "$STAGE/lib/"; done
rm -f "$OUT/ygomaster-module.zip"; (cd "$STAGE" && zip -qr9 "$OUT/ygomaster-module.zip" .)
# managed side -> /sdcard/Android/data/jp.konami.masterduel/files/YgoMaster
M=$OUT/YgoMaster; rm -rf "$M/mono" && mkdir -p "$M/mono"
cp "$MONO"/lib/net10.0/*.dll "$MONO/native/System.Private.CoreLib.dll" "$M/mono/"
cp "$ROOT/managed/out/YgoMasterAndroid.dll" "$ROOT/managed/out/YgoMasterClient.dll" "$ROOT/managed/out/YgoMaster.dll" "$M/"
# bottom-screen Duel Companion, loaded into the game by libygomaster.so
"$ROOT/companion/build.sh" >/dev/null && cp "$ROOT/companion/out/companion.dex" "$M/"
# Thor button badges (tools/make-pad-glyphs.py)
rm -rf "$M/PadGlyphs" && cp -r "$ROOT/assets/padglyphs" "$M/PadGlyphs"
# upstream Data (settings, card lists, solo, shop...). Player saves live in Data/Players: never overwrite on device.
# + YgoMaster-TCG campaign data (third_party/YgoMaster-TCG, pinned checkout) unless NO_TCG=1
if [ -z "$NO_TCG" ] && [ -d "$ROOT/third_party/YgoMaster-TCG/YgoMaster/Data" ]; then
  python3 -I "$ROOT/tools/merge-tcg.py" "$ROOT/upstream/YgoMaster/YgoMaster/Data" "$ROOT/third_party/YgoMaster-TCG/YgoMaster/Data" "$M/Data"
else
  rm -rf "$M/Data" && cp -r "$ROOT/upstream/YgoMaster/YgoMaster/Data" "$M/Data"
fi
echo "module: $OUT/ygomaster-module.zip  managed: $M"
