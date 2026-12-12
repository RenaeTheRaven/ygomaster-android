#!/bin/sh
# Import a trusted tar archive of the 2.9.0 files/cache/0000 directory contents.
# Usage: tools/import-rootless-cache.sh DEVICE_SERIAL CACHE.tar
set -eu
[ "$#" -eq 2 ] || { echo "Usage: $0 DEVICE_SERIAL CACHE.tar" >&2; exit 2; }
serial=$1
archive=$2
package=dev.renae.masterduel
namespace=files/cache

# Reject archives with links, absolute paths or paths outside the staging directory.
python3 - "$archive" <<'PY'
import sys
import tarfile
from pathlib import PurePosixPath

has_files = False
with tarfile.open(sys.argv[1], "r:") as archive:
    for member in archive:
        path = PurePosixPath(member.name)
        if path.is_absolute() or ".." in path.parts or not (member.isdir() or member.isfile()):
            raise SystemExit(f"Unsupported archive entry: {member.name!r}")
        has_files |= member.isfile() and member.size > 0
if not has_files:
    raise SystemExit("Archive contains no asset files")
PY

adb -s "$serial" shell run-as "$package" id
adb -s "$serial" shell am force-stop "$package"
stage=$(adb -s "$serial" shell run-as "$package" sh -c "'mkdir -p $namespace && mktemp -d $namespace/.import.XXXXXX'" | tr -d '\r')
case "$stage" in files/cache/.import.*) ;; *) echo "Invalid staging directory" >&2; exit 1;; esac
adb -s "$serial" shell -T run-as "$package" tar -xf - -C "$stage" < "$archive"
adb -s "$serial" shell run-as "$package" sh -c "'
    set -e
    if [ -e $namespace/0000 ]; then
        backup=\$(mktemp -d $namespace/.previous.XXXXXX)
        mv $namespace/0000 \$backup/
    fi
    mv $stage $namespace/0000
    du -sh $namespace/0000
'"
