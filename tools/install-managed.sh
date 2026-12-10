# root: copy managed files into the game's external files dir with matching owner/label
SRC=/data/local/tmp/YgoMaster
DST=/data/media/0/Android/data/jp.konami.masterduel/files
[ -d "$DST" ] || { echo "no $DST"; exit 1; }
OWNER=$(stat -c %u:%g "$DST"); CTX=$(ls -Zd "$DST" | awk '{print $1}')
rm -rf "$DST/YgoMaster/mono" "$DST/YgoMaster/YgoMasterAndroid.dll"
mkdir -p "$DST/YgoMaster" && cp -r "$SRC/." "$DST/YgoMaster/"
chown -R "$OWNER" "$DST/YgoMaster"; find "$DST/YgoMaster" -type d -exec chmod 2770 {} +; find "$DST/YgoMaster" -type f -exec chmod 0660 {} +
chcon -R "$CTX" "$DST/YgoMaster"
rm -rf "$SRC"
echo "owner=$OWNER ctx=$CTX"; ls -lZ "$DST/YgoMaster" | head -4; ls "$DST/YgoMaster/mono" | wc -l
