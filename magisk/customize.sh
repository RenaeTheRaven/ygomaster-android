# Sourced by Magisk after the installer has extracted the module ZIP.
PKG=jp.konami.masterduel
GAME=/data/user/0/$PKG
DEST=/data/media/0/Android/data/$PKG/files
PAYLOAD=$MODPATH/managed-payload

ui_print "- YgoMaster for Master Duel 2.9.0 (ARM64)"
ui_print "- A legitimate Master Duel installation and its completed in-game download are required."
[ "$ARCH" = arm64 ] || abort "! This build requires ARM64 Android."
[ -d "$PAYLOAD" ] || return 0
dumpsys package "$PKG" | grep -q 'versionName=2\.9\.0$' ||
  abort "! Install the supported official Master Duel 2.9.0 build first."
[ -d "$DEST" ] && [ -d "$GAME/files/cache/0000" ] ||
  abort "! Open official Master Duel and finish its game data download first."
CACHE_KB=$(du -sk "$GAME/files/cache/0000" | awk '{print $1}')
[ "${CACHE_KB:-0}" -ge 1048576 ] ||
  abort "! Game cache is too small. Complete the official in-game download first."

am force-stop "$PKG" || abort "! Could not stop Master Duel."
OWNER=$(stat -c %u:%g "$DEST") || abort "! Could not read game folder ownership."
CONTEXT=$(ls -Zd "$DEST" | awk '{print $1}')
TARGET=$DEST/YgoMaster
mkdir -p "$TARGET/Data" || abort "! Could not prepare the YgoMaster folder."
cp -R "$PAYLOAD/mono" "$PAYLOAD/PadGlyphs" "$TARGET/" ||
  abort "! Could not install the managed runtime."
cp "$PAYLOAD/"*.dll "$PAYLOAD/companion.dex" "$TARGET/" ||
  abort "! Could not install the managed client."
# Keep existing settings and player data on upgrades.
cp -Rn "$PAYLOAD/Data/." "$TARGET/Data/" || abort "! Could not install YgoMaster data."
chown -R "$OWNER" "$TARGET" || abort "! Could not set game folder ownership."
find "$TARGET" -type d -exec chmod 2770 {} + || abort "! Could not set directory permissions."
find "$TARGET" -type f -exec chmod 0660 {} + || abort "! Could not set file permissions."
chcon -R "$CONTEXT" "$TARGET" || abort "! Could not set the game folder label."
rm -rf "$PAYLOAD"
ui_print "- Reboot with Zygisk enabled to start YgoMaster."
