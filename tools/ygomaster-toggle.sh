#!/bin/sh
# Turn YgoMaster on/off on the Thor (over adb, needs root). Takes effect at the next game launch.
#   tools/ygomaster-toggle.sh off   -> official Master Duel (nothing loaded into the game)
#   tools/ygomaster-toggle.sh on    -> offline YgoMaster
#   tools/ygomaster-toggle.sh       -> show state
F=/data/adb/modules/ygomaster/off
case "$1" in
  off) adb shell "su -c 'am force-stop jp.konami.masterduel; touch $F'" && echo "YgoMaster OFF (official game)";;
  on)  adb shell "su -c 'am force-stop jp.konami.masterduel; rm -f $F'" && echo "YgoMaster ON (offline)";;
  *)   adb shell "su -c '[ -e $F ] && echo OFF || echo ON'";;
esac
