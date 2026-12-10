# root: refresh libygomaster.so in the module and managed files in the game dir.
# Stop the game first and replace files via rename: overwriting a library that a running
# process has mapped corrupts that process (it reads pages of the new file).
# Data/Players (offline saves) is always kept. Set RESET_PLAYERS=1 to move it aside instead.
am force-stop jp.konami.masterduel
M=/data/adb/modules/ygomaster/lib
if [ -f /data/local/tmp/libygomaster.so ]; then
  cp /data/local/tmp/libygomaster.so $M/libygomaster.so.new && chmod 644 $M/libygomaster.so.new && chcon u:object_r:system_file:s0 $M/libygomaster.so.new && mv -f $M/libygomaster.so.new $M/libygomaster.so
  rm /data/local/tmp/libygomaster.so
fi
DST=/data/media/0/Android/data/jp.konami.masterduel/files/YgoMaster
OWNER=$(stat -c %u:%g "$DST"); CTX=$(ls -Zd "$DST" | awk '{print $1}')
for f in /data/local/tmp/ygom-managed/*; do
  [ -e "$f" ] || continue; b=$(basename "$f")
  rm -rf "$DST/$b.new"; cp -r "$f" "$DST/$b.new"
  if [ "$b" = Data ] && [ -d "$DST/Data/Players" ]; then
    if [ -n "$RESET_PLAYERS" ]; then mv "$DST/Data/Players" "$DST/Players.pre-$(date +%Y%m%d-%H%M%S)"; echo "old Players moved aside"
    else rm -rf "$DST/Data.new/Players"; mv "$DST/Data/Players" "$DST/Data.new/Players"; fi
  fi
  rm -rf "$DST/$b"; mv "$DST/$b.new" "$DST/$b"
done
rm -rf /data/local/tmp/ygom-managed
chown -R "$OWNER" "$DST"; chcon -R "$CTX" "$DST"; echo deployed
