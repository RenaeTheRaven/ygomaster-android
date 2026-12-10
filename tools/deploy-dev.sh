# root: refresh libygomaster.so in the module and the managed bootstrap in the game dir
M=/data/adb/modules/ygomaster/lib
if [ -f /data/local/tmp/libygomaster.so ]; then cp /data/local/tmp/libygomaster.so $M/ && chmod 644 $M/libygomaster.so && chcon u:object_r:system_file:s0 $M/libygomaster.so; rm /data/local/tmp/libygomaster.so; fi
DST=/data/media/0/Android/data/jp.konami.masterduel/files/YgoMaster
OWNER=$(stat -c %u:%g "$DST"); CTX=$(ls -Zd "$DST" | awk '{print $1}')
for f in /data/local/tmp/ygom-managed/*; do [ -e "$f" ] || continue; cp -r "$f" "$DST/"; done
rm -rf /data/local/tmp/ygom-managed
chown -R "$OWNER" "$DST"; chcon -R "$CTX" "$DST"; echo deployed
